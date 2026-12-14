package store

// Hàng đợi e_treasury_ref (docs/01 BR-046, docs/05 mục 5.10, land_parcel V013) ghi qua
// TreasuryService.QueueTreasuryRefMismatch và đóng qua CloseTreasuryRefMismatch. integration-gateway chỉ chép:
// dòng đối soát và quyết định xử lý thuộc transaction-service (kiểm toán, ghi mốc sync_error_resolution do bên đó
// làm, docs/04 QT-I9). Không gọi Kho bạc, không tự gán khoản thu.

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// Mã đầu nối và mã lỗi của hàng đợi e_treasury_ref.
const (
	treasuryEndpoint  = "treasury"
	treasuryErrorCode = "e_treasury_ref"
)

// ErrTreasuryKeyReused báo treasury_reconciliation_id đã dùng cho một bút toán khác (khác treasury_ref hoặc số tiền),
// hoặc mục đã đóng bằng một quyết định khác. Tầng gRPC trả ALREADY_EXISTS, IDEMPOTENCY_KEY_REUSED.
var ErrTreasuryKeyReused = errors.New("treasury_reconciliation_id đã dùng cho nội dung khác")

// ErrTreasuryQueueNotFound báo không có mục e_treasury_ref của dòng đối soát.
var ErrTreasuryQueueNotFound = errors.New("không có mục e_treasury_ref của dòng đối soát")

// TreasuryMismatch là một dòng đối soát không khớp mã hồ sơ. Các trường đã kiểm dạng ở tầng gRPC.
type TreasuryMismatch struct {
	ReconciliationID     string
	TreasuryRef          string
	AmountVND            int64
	Memo                 string
	ValueDate            string // YYYY-MM-DD
	ReconciliationStatus string
	PaymentTransactionID string // rỗng thì null
	CaseID               string // rỗng thì null
	AdminUnitCode        string // rỗng thì null: chỉ cán bộ toàn thành phố thấy (V008)
	At                   time.Time
}

// TreasuryQueued là mục sync_error_queue ứng với dòng đối soát.
type TreasuryQueued struct {
	SyncErrorID string
	Created     bool
}

// treasuryExternal là external_value của mục: bút toán theo Kho bạc, để cán bộ đối chiếu ở A-11.
func treasuryExternal(in TreasuryMismatch) ([]byte, error) {
	return json.Marshal(map[string]any{"source": "treasury_reconciliation", "treasury_ref": in.TreasuryRef,
		"amount_vnd": in.AmountVND, "memo": in.Memo, "value_date": in.ValueDate,
		"reconciliation_status": in.ReconciliationStatus})
}

// QueueTreasuryRefMismatch ghi mục e_treasury_ref, mỗi treasury_reconciliation_id một mục (uq_sync_error_treasury_recon,
// kể cả khi đã đóng). Gọi lại cùng treasury_ref, số tiền trả mục đã có (Created = false); khác thì
// ErrTreasuryKeyReused. Mục mới phát sync.error_queued và audit.entry_recorded trong cùng giao dịch.
func (s *Store) QueueTreasuryRefMismatch(ctx context.Context, in TreasuryMismatch) (TreasuryQueued, error) {
	var r TreasuryQueued
	ev, err := treasuryExternal(in)
	if err != nil {
		return r, fmt.Errorf("external_value: %w", err)
	}
	err = s.tx(ctx, func(t pgx.Tx) error {
		e := t.QueryRow(ctx, `INSERT INTO land_parcel.sync_error_queue
			(id, endpoint_code, error_code, error_message, case_id, payment_transaction_id, external_value,
			 first_seen_at, last_seen_at, admin_unit_code, treasury_reconciliation_id)
			VALUES ($1, $2, $3, $4, $5::uuid, $6::uuid, $7, $8, $8, $9, $10::uuid)
			ON CONFLICT (treasury_reconciliation_id) WHERE treasury_reconciliation_id IS NOT NULL DO NOTHING
			RETURNING id::text`,
			events.NewID(), treasuryEndpoint, treasuryErrorCode,
			"Bút toán Kho bạc không khớp khoản phải thu ("+in.ReconciliationStatus+"), chờ cán bộ gán thủ công.",
			nullable(in.CaseID), nullable(in.PaymentTransactionID), ev, in.At, nullable(in.AdminUnitCode),
			in.ReconciliationID).Scan(&r.SyncErrorID)
		if errors.Is(e, pgx.ErrNoRows) {
			return existingTreasury(ctx, t, in, &r)
		}
		if e != nil {
			return fmt.Errorf("ghi mục e_treasury_ref: %w", e)
		}
		r.Created = true
		return emitTreasuryQueued(ctx, t, in, r.SyncErrorID)
	})
	if err != nil {
		return TreasuryQueued{}, err
	}
	return r, nil
}

func existingTreasury(ctx context.Context, t pgx.Tx, in TreasuryMismatch, r *TreasuryQueued) error {
	var ref *string
	var amount *int64
	err := t.QueryRow(ctx, `SELECT id::text, external_value->>'treasury_ref', (external_value->>'amount_vnd')::bigint
		FROM land_parcel.sync_error_queue WHERE treasury_reconciliation_id = $1::uuid`, in.ReconciliationID).
		Scan(&r.SyncErrorID, &ref, &amount)
	if err != nil {
		return fmt.Errorf("đọc mục e_treasury_ref đã có: %w", err)
	}
	if ref == nil || amount == nil || *ref != in.TreasuryRef || *amount != in.AmountVND {
		return ErrTreasuryKeyReused
	}
	r.Created = false
	return nil
}

// emitTreasuryQueued ghi sync.error_queued và nhật ký kiểm toán của mục mới; chi tiết không có nội dung chuyển khoản.
func emitTreasuryQueued(ctx context.Context, t pgx.Tx, in TreasuryMismatch, id string) error {
	queued, err := events.NewSyncErrorQueued(ctx, id, treasuryErrorCode, "", 1, in.At)
	if err != nil {
		return err
	}
	audit, err := events.NewAuditEntry(ctx, events.Audit{
		ActionCode:    "sync_error.queue",
		ActionLabel:   "Bút toán Kho bạc không khớp mã hồ sơ, đưa vào hàng đợi lỗi đồng bộ",
		TargetType:    "sync_error_queue",
		TargetID:      id,
		TargetLabel:   "Đối soát Kho bạc " + in.TreasuryRef,
		Result:        "needs_review",
		AdminUnitCode: in.AdminUnitCode,
		Details: map[string]any{"error_code": treasuryErrorCode, "treasury_reconciliation_id": in.ReconciliationID,
			"reconciliation_status": in.ReconciliationStatus},
	}, in.At)
	if err != nil {
		return err
	}
	return insertOutbox(ctx, t, queued, audit)
}

// TreasuryResolution là quyết định đã ghi ở transaction-service cho một dòng đối soát.
type TreasuryResolution struct {
	ReconciliationID string
	Action           string // chk_seq_action
	ResolvedBy       string // identity.officer.id
	ResolvedAt       time.Time
	Note             string
	AuditLogID       string // resolution_audit_log_id
}

// CloseTreasuryRefMismatch đóng mục e_treasury_ref đang mở bằng quyết định đã ghi (no_action thành ignored, còn lại
// resolved; docs/04 QT-I8). Mục đã đóng với cùng resolution_audit_log_id: trả lại mục (idempotent); đã đóng bằng
// quyết định khác: ErrTreasuryKeyReused; không có mục: ErrTreasuryQueueNotFound. Không phát sự kiện: kiểm toán và ghi
// mốc quyết định do transaction-service làm.
func (s *Store) CloseTreasuryRefMismatch(ctx context.Context, in TreasuryResolution) (string, error) {
	var id string
	status := "resolved"
	if in.Action == "no_action" {
		status = "ignored"
	}
	err := s.tx(ctx, func(t pgx.Tx) error {
		var cur string
		var audit *string
		e := t.QueryRow(ctx, `SELECT id::text, status::text, resolution_audit_log_id::text FROM land_parcel.sync_error_queue
			WHERE treasury_reconciliation_id = $1::uuid FOR UPDATE`, in.ReconciliationID).Scan(&id, &cur, &audit)
		if errors.Is(e, pgx.ErrNoRows) {
			return ErrTreasuryQueueNotFound
		}
		if e != nil {
			return fmt.Errorf("đọc mục e_treasury_ref: %w", e)
		}
		if cur == "resolved" || cur == "ignored" {
			if audit != nil && *audit == in.AuditLogID {
				return nil
			}
			return ErrTreasuryKeyReused
		}
		if _, err := t.Exec(ctx, `UPDATE land_parcel.sync_error_queue SET status = $2, resolution_action = $3,
			resolved_by = $4::uuid, resolved_at = $5, resolution_note = $6, resolution_audit_log_id = $7::uuid,
			version = version + 1 WHERE id = $1::uuid`, id, status, in.Action, in.ResolvedBy, in.ResolvedAt, in.Note,
			in.AuditLogID); err != nil {
			return fmt.Errorf("đóng mục e_treasury_ref: %w", err)
		}
		return nil
	})
	if err != nil {
		return "", err
	}
	return id, nil
}
