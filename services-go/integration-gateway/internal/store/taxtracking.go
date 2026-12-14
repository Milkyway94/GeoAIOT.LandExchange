package store

// Theo dõi tờ khai thuế chưa có kết quả (land_parcel.tax_declaration_tracking, V013, docs/03 mục 10.26a). Ghi khi
// TaxService.SubmitTaxDeclaration; tác vụ tax_obligation thăm dò dòng processing và phát tax.notice_received ĐÚNG MỘT
// LẦN mỗi tờ khai (result_event_id), cùng giao dịch với việc ghi kết quả. Bảng không có dữ liệu cá nhân.

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// ErrTaxKeyReused báo declaration_ref đã theo dõi cho một hồ sơ khác.
var ErrTaxKeyReused = errors.New("declaration_ref đã dùng cho hồ sơ khác")

// TaxTracking là một dòng tax_declaration_tracking.
type TaxTracking struct {
	ID             string
	DeclarationRef string
	DeclarationID  string
	CaseID         string
	CaseCode       string
	Status         string
	PollCount      int
}

// TaxResult là kết quả cơ quan thuế trả cho một tờ khai (determined hoặc rejected).
type TaxResult struct {
	Status      string // determined, rejected
	ResultAt    time.Time
	TaxNoticeNo *string
	// Event dựng tax.notice_received với tracking_id; bắt buộc.
	Event func(trackingID string) (events.Outbox, error)
}

const taxCols = `id::text, declaration_ref::text, COALESCE(declaration_id, ''), case_id::text, case_code, status, poll_count`

func scanTax(row pgx.Row) (TaxTracking, error) {
	var t TaxTracking
	err := row.Scan(&t.ID, &t.DeclarationRef, &t.DeclarationID, &t.CaseID, &t.CaseCode, &t.Status, &t.PollCount)
	return t, err
}

// TrackTaxDeclaration ghi dòng theo dõi của tờ khai vừa nộp (idempotent theo declaration_ref: gọi lại trả dòng đã có;
// khác case_id thì ErrTaxKeyReused). res khác nil (cơ quan thuế trả kết quả đồng bộ) thì ghi kết quả và phát
// tax.notice_received trong CÙNG giao dịch (tax_service.proto: một đường nhận kết quả).
func (s *Store) TrackTaxDeclaration(ctx context.Context, in TaxTracking, res *TaxResult, at time.Time) (TaxTracking, error) {
	var out TaxTracking
	err := s.tx(ctx, func(t pgx.Tx) error {
		var err error
		out, err = scanTax(t.QueryRow(ctx, `INSERT INTO land_parcel.tax_declaration_tracking
			(id, declaration_ref, declaration_id, case_id, case_code, submitted_at, next_poll_at)
			VALUES ($1, $2::uuid, $3, $4::uuid, $5, $6, $6)
			ON CONFLICT (declaration_ref) DO NOTHING RETURNING `+taxCols,
			events.NewID(), in.DeclarationRef, nullable(in.DeclarationID), in.CaseID, in.CaseCode, at))
		if errors.Is(err, pgx.ErrNoRows) {
			out, err = scanTax(t.QueryRow(ctx, `SELECT `+taxCols+` FROM land_parcel.tax_declaration_tracking
				WHERE declaration_ref = $1::uuid FOR UPDATE`, in.DeclarationRef))
			if err != nil {
				return fmt.Errorf("đọc dòng theo dõi tờ khai: %w", err)
			}
			if out.CaseID != in.CaseID {
				return ErrTaxKeyReused
			}
		} else if err != nil {
			return fmt.Errorf("ghi dòng theo dõi tờ khai: %w", err)
		}
		if res == nil || out.Status != "processing" {
			return nil
		}
		if err := completeTax(ctx, t, out.ID, *res); err != nil {
			return err
		}
		out.Status = res.Status
		return nil
	})
	return out, err
}

func completeTax(ctx context.Context, t pgx.Tx, id string, res TaxResult) error {
	if res.Event == nil {
		return errors.New("kết quả tờ khai thiếu sự kiện tax.notice_received")
	}
	ev, err := res.Event(id)
	if err != nil {
		return err
	}
	if err := insertOutbox(ctx, t, ev); err != nil {
		return err
	}
	if _, err := t.Exec(ctx, `UPDATE land_parcel.tax_declaration_tracking SET status = $2, result_at = $3,
		tax_notice_no = $4, result_event_id = $5::uuid, version = version + 1 WHERE id = $1::uuid`,
		id, res.Status, res.ResultAt, res.TaxNoticeNo, ev.ID); err != nil {
		return fmt.Errorf("ghi kết quả tờ khai: %w", err)
	}
	return nil
}

// ClaimDueTaxDeclarations nhận tối đa limit dòng processing đến hạn thăm dò (FOR UPDATE SKIP LOCKED: nhiều bản sao
// service không thăm dò trùng), tăng poll_count, đặt last_polled_at = now và next_poll_at = next. Lời gọi cơ quan thuế
// chạy NGOÀI giao dịch này.
func (s *Store) ClaimDueTaxDeclarations(ctx context.Context, now, next time.Time, limit int) ([]TaxTracking, error) {
	var out []TaxTracking
	err := s.tx(ctx, func(t pgx.Tx) error {
		rows, err := t.Query(ctx, `UPDATE land_parcel.tax_declaration_tracking SET poll_count = poll_count + 1,
			last_polled_at = $1, next_poll_at = $2, version = version + 1
			WHERE id IN (SELECT id FROM land_parcel.tax_declaration_tracking
			  WHERE status = 'processing' AND next_poll_at <= $1 ORDER BY next_poll_at LIMIT $3 FOR UPDATE SKIP LOCKED)
			RETURNING `+taxCols, now, next, limit)
		if err != nil {
			return fmt.Errorf("nhận tờ khai đến hạn thăm dò: %w", err)
		}
		defer rows.Close()
		for rows.Next() {
			tt, err := scanTax(rows)
			if err != nil {
				return fmt.Errorf("đọc tờ khai đến hạn: %w", err)
			}
			out = append(out, tt)
		}
		return rows.Err()
	})
	return out, err
}

// CompleteTaxDeclaration ghi kết quả của một dòng còn processing và phát tax.notice_received cùng giao dịch. Dòng đã
// có kết quả (bản sao khác đã ghi) thì không làm gì, trả false.
func (s *Store) CompleteTaxDeclaration(ctx context.Context, id string, res TaxResult) (bool, error) {
	done := false
	err := s.tx(ctx, func(t pgx.Tx) error {
		var st string
		if err := t.QueryRow(ctx, `SELECT status FROM land_parcel.tax_declaration_tracking WHERE id = $1::uuid FOR UPDATE`,
			id).Scan(&st); err != nil {
			return fmt.Errorf("đọc dòng theo dõi tờ khai: %w", err)
		}
		if st != "processing" {
			return nil
		}
		done = true
		return completeTax(ctx, t, id, res)
	})
	return done, err
}

// AbandonTaxDeclaration đánh dấu abandoned khi quá số lần thăm dò tối đa (CẦN CHỐT: CC-17) và ghi kèm sự kiện
// (kiểm toán, cảnh báo) cùng giao dịch. Không tự quyết thay cơ quan thuế: không phát tax.notice_received.
func (s *Store) AbandonTaxDeclaration(ctx context.Context, id string, at time.Time, evs ...events.Outbox) (bool, error) {
	done := false
	err := s.tx(ctx, func(t pgx.Tx) error {
		tag, err := t.Exec(ctx, `UPDATE land_parcel.tax_declaration_tracking SET status = 'abandoned', result_at = $2,
			version = version + 1 WHERE id = $1::uuid AND status = 'processing'`, id, at)
		if err != nil {
			return fmt.Errorf("đánh dấu bỏ theo dõi tờ khai: %w", err)
		}
		if tag.RowsAffected() == 0 {
			return nil
		}
		done = true
		return insertOutbox(ctx, t, evs...)
	})
	return done, err
}
