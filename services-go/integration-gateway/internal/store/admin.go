package store

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// Truy cập của tuyến quản trị (task T2.10, T2.10b): giao dịch mang biến phiên của CÁN BỘ, không
// phải system. Phạm vi phường xã thực thi bằng chính sách hàng p_sync_error_scope của
// sync_error_queue (land_parcel V008, RLS-07) trên hai cột admin_unit_code và
// admin_unit_candidate_codes, theo common.app_case_unit_in_scope đọc các biến phiên đó (docs/06
// mục 3.2, 3.3; CLAUDE.md ràng buộc 10; AC-002 cho địa bàn tạm). Hàm loại phiên mang system_admin
// (RLS-02, ràng buộc 9). Câu truy vấn không tự lọc phạm vi: bản ghi ngoài phạm vi không hiện ra
// với phiên cán bộ.

// Scope là ngữ cảnh phạm vi của cán bộ cho một giao dịch.
type Scope struct {
	OfficerID          string
	RoleCodes          []string
	AdminUnitCodes     []string
	CityWide           bool
	CanViewCaseContent bool
}

// ErrNotFound báo không có bản ghi, hoặc bản ghi nằm ngoài phạm vi (không phân biệt, docs/06
// mục 7.1 chặng 3).
var ErrNotFound = errors.New("không tìm thấy")

const officerSessionSQL = `SELECT set_config('app.actor_kind', 'officer', true),
       set_config('app.actor_id', $1, true),
       set_config('app.roles', $2, true),
       set_config('app.admin_unit_codes', $3, true),
       set_config('app.city_wide', $4, true),
       set_config('app.can_view_case_content', $5, true)`

// pgArray dựng mảng văn bản cú pháp PostgreSQL, mỗi phần tử trong nháy kép.
func pgArray(items []string) string {
	q := make([]string, 0, len(items))
	for _, s := range items {
		q = append(q, `"`+strings.NewReplacer(`\`, `\\`, `"`, `\"`).Replace(s)+`"`)
	}
	return "{" + strings.Join(q, ",") + "}"
}

func onOff(b bool) string {
	if b {
		return "on"
	}
	return "off"
}

// officerTx chạy fn trong giao dịch đã đặt sáu biến phiên của cán bộ.
func (s *Store) officerTx(ctx context.Context, sc Scope, fn func(pgx.Tx) error) (err error) {
	if sc.OfficerID == "" {
		return errors.New("thiếu mã cán bộ cho giao dịch quản trị")
	}
	t, err := s.pool.Begin(ctx)
	if err != nil {
		return fmt.Errorf("mở giao dịch: %w", err)
	}
	defer func() {
		if err != nil {
			_ = t.Rollback(context.WithoutCancel(ctx))
		}
	}()
	codes := sc.AdminUnitCodes
	if sc.CityWide {
		codes = nil
	}
	if _, err = t.Exec(ctx, officerSessionSQL, sc.OfficerID, pgArray(sc.RoleCodes), pgArray(codes),
		onOff(sc.CityWide), onOff(sc.CanViewCaseContent)); err != nil {
		return fmt.Errorf("đặt biến phiên: %w", err)
	}
	if err = fn(t); err != nil {
		return err
	}
	if err = t.Commit(ctx); err != nil {
		return fmt.Errorf("commit: %w", err)
	}
	return nil
}

const syncErrorCols = `q.id::text, q.endpoint_code, q.error_code::text, q.error_message, q.parcel_id::text,
  q.case_id::text, q.payment_transaction_id::text, q.platform_value, q.external_value, q.occurrence_count,
  q.first_seen_at, q.last_seen_at, q.status::text, q.resolution_action, q.resolved_by::text, q.resolved_at,
  q.resolution_note, q.locked_parcel, q.version, q.ilis_parcel_id, q.admin_unit_code, q.admin_unit_candidate_codes,
  q.resolution_audit_log_id::text, q.reconcile_request_id::text`

// SyncError là một dòng sync_error_queue.
type SyncError struct {
	ID                   string
	EndpointCode         string
	ErrorCode            string
	ErrorMessage         string
	ParcelID             *string
	CaseID               *string
	PaymentTransactionID *string
	PlatformValue        map[string]any
	ExternalValue        map[string]any
	OccurrenceCount      int
	FirstSeenAt          time.Time
	LastSeenAt           time.Time
	Status               string
	ResolutionAction     *string
	ResolvedBy           *string
	ResolvedAt           *time.Time
	ResolutionNote       *string
	LockedParcel         bool
	Version              int
	// IlisParcelID là mã thửa phía iLIS; nil khi không biết.
	IlisParcelID *string
	// AdminUnitCode là phường, xã của thửa (cột admin_unit_code); rỗng khi chưa biết.
	AdminUnitCode string
	// CandidateCodes là đơn vị ứng viên (cột admin_unit_candidate_codes, AC-002).
	CandidateCodes []string
	// ResolutionAuditLogID là id dòng nhật ký của quyết định, cũng là ledger_record.record_id của
	// sync_error_resolution (land_parcel V010, docs/04 QT-I9); nil khi chưa có quyết định.
	ResolutionAuditLogID *string
	// ReconcileRequestID là request_id của yêu cầu đối chiếu do công dân gửi (land_parcel V009,
	// docs/04 QT-I11); nil với bản ghi do đồng bộ phát hiện. Không đọc requested_by_citizen_id,
	// request_payload_sha256: danh tính công dân không thuộc SyncError.
	ReconcileRequestID *string
}

func scanSyncError(row pgx.Row) (SyncError, error) {
	var e SyncError
	var pv, ev []byte
	var unit *string
	if err := row.Scan(&e.ID, &e.EndpointCode, &e.ErrorCode, &e.ErrorMessage, &e.ParcelID, &e.CaseID,
		&e.PaymentTransactionID, &pv, &ev, &e.OccurrenceCount, &e.FirstSeenAt, &e.LastSeenAt, &e.Status,
		&e.ResolutionAction, &e.ResolvedBy, &e.ResolvedAt, &e.ResolutionNote, &e.LockedParcel, &e.Version,
		&e.IlisParcelID, &unit, &e.CandidateCodes, &e.ResolutionAuditLogID, &e.ReconcileRequestID); err != nil {
		return SyncError{}, err
	}
	if unit != nil {
		e.AdminUnitCode = *unit
	}
	if e.CandidateCodes == nil {
		e.CandidateCodes = []string{}
	}
	for _, x := range []struct {
		raw []byte
		dst *map[string]any
	}{{pv, &e.PlatformValue}, {ev, &e.ExternalValue}} {
		if len(x.raw) == 0 {
			continue
		}
		if err := json.Unmarshal(x.raw, x.dst); err != nil {
			// jsonb không phải đối tượng (mảng, giá trị đơn): bỏ qua để không lộ dạng lạ.
			*x.dst = nil
		}
	}
	return e, nil
}

// SyncErrorFilter là bộ lọc danh sách.
type SyncErrorFilter struct {
	EndpointCode string
	ErrorCodes   []string
	Statuses     []string
	Page         int
	PageSize     int
}

// ReadHook chạy trong cùng giao dịch đọc, trả sự kiện kiểm toán cần ghi (AC-056: lượt đọc dữ
// liệu cá nhân ghi nhật ký; AC-053: ghi nhật ký thất bại thì không trả dữ liệu).
type ReadHook func(rows []SyncError) ([]events.Outbox, error)

// ListSyncErrors trả một trang bản ghi trong phạm vi cán bộ và tổng số.
func (s *Store) ListSyncErrors(ctx context.Context, sc Scope, f SyncErrorFilter, hook ReadHook) ([]SyncError, int, error) {
	var out []SyncError
	total := 0
	where := `WHERE ($1::text IS NULL OR q.endpoint_code = $1)
	  AND (cardinality($2::text[]) = 0 OR q.error_code::text = ANY ($2))
	  AND (cardinality($3::text[]) = 0 OR q.status::text = ANY ($3))`
	var endpoint *string
	if f.EndpointCode != "" {
		endpoint = &f.EndpointCode
	}
	codes, statuses := nonNil(f.ErrorCodes), nonNil(f.Statuses)
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		if err := t.QueryRow(ctx, `SELECT count(*) FROM land_parcel.sync_error_queue q `+where,
			endpoint, codes, statuses).Scan(&total); err != nil {
			return fmt.Errorf("đếm hàng đợi lỗi đồng bộ: %w", err)
		}
		rows, err := t.Query(ctx, `SELECT `+syncErrorCols+` FROM land_parcel.sync_error_queue q `+where+`
			ORDER BY q.last_seen_at DESC, q.id DESC LIMIT $4 OFFSET $5`,
			endpoint, codes, statuses, f.PageSize, (f.Page-1)*f.PageSize)
		if err != nil {
			return fmt.Errorf("đọc hàng đợi lỗi đồng bộ: %w", err)
		}
		defer rows.Close()
		for rows.Next() {
			e, err := scanSyncError(rows)
			if err != nil {
				return fmt.Errorf("đọc dòng hàng đợi lỗi đồng bộ: %w", err)
			}
			out = append(out, e)
		}
		if err := rows.Err(); err != nil {
			return fmt.Errorf("đọc hàng đợi lỗi đồng bộ: %w", err)
		}
		return runHook(ctx, t, hook, out)
	})
	return out, total, err
}

func nonNil(v []string) []string {
	if v == nil {
		return []string{}
	}
	return v
}

func runHook(ctx context.Context, t pgx.Tx, hook ReadHook, rows []SyncError) error {
	if hook == nil {
		return nil
	}
	evs, err := hook(rows)
	if err != nil {
		return err
	}
	return insertOutbox(ctx, t, evs...)
}

// GetSyncError trả một bản ghi trong phạm vi; ngoài phạm vi hay không có thì ErrNotFound.
func (s *Store) GetSyncError(ctx context.Context, sc Scope, id string, hook ReadHook) (SyncError, error) {
	var e SyncError
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		var err error
		e, err = scanSyncError(t.QueryRow(ctx, `SELECT `+syncErrorCols+`
			FROM land_parcel.sync_error_queue q WHERE q.id = $1::uuid`, id))
		if errors.Is(err, pgx.ErrNoRows) {
			return ErrNotFound
		}
		if err != nil {
			return fmt.Errorf("đọc bản ghi lỗi đồng bộ: %w", err)
		}
		return runHook(ctx, t, hook, []SyncError{e})
	})
	return e, err
}

// Resolution là thay đổi ghi vào bản ghi lỗi khi cán bộ quyết định.
type Resolution struct {
	Action string
	Status string
	Note   string
	// AuditLogID là id dòng nhật ký quyết định do bên gọi sinh trước câu UPDATE, ghi vào
	// resolution_audit_log_id trong cùng câu (chk_seq_resolution_audit, land_parcel V010) và dùng
	// làm aggregate_id của audit.entry_recorded, ledger_record.record_id (docs/09 mục 9.6). Bắt buộc.
	AuditLogID string
}

// Decider kiểm bản ghi hiện hành (đã khoá FOR UPDATE) và trả thay đổi.
type Decider func(cur SyncError) (Resolution, error)

// AuditBuilder dựng sự kiện kiểm toán từ bản ghi đã cập nhật, trong cùng giao dịch.
type AuditBuilder func(updated SyncError) ([]events.Outbox, error)

// recountPending đếm lại pending_error_count của đầu nối trên MỌI bản ghi, không chỉ bản ghi
// trong phạm vi của cán bộ: câu đếm chạy dưới biến phiên system của tài khoản dịch vụ
// (p_sync_error_system). Chỉ gọi ở cuối giao dịch, sau mọi câu đọc ghi sync_error_queue dưới
// phiên cán bộ; phần còn lại chỉ ghi hộp thư ra (không có chính sách hàng). Câu đếm không trả
// dòng nào cho cán bộ.
func recountPending(ctx context.Context, t pgx.Tx, endpoint string) error {
	if _, err := t.Exec(ctx, sessionSQL); err != nil {
		return fmt.Errorf("đặt biến phiên system để đếm lỗi chờ: %w", err)
	}
	if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_endpoint SET
		pending_error_count = (SELECT count(*) FROM land_parcel.sync_error_queue
		  WHERE endpoint_code = $1 AND status IN ('open', 'investigating')),
		version = version + 1 WHERE code = $1`, endpoint); err != nil {
		return fmt.Errorf("cập nhật số lỗi chờ của đầu nối: %w", err)
	}
	return nil
}

// ResolveSyncError khoá bản ghi trong phạm vi, gọi decide, ghi phán quyết (chỉ các cột phán
// quyết; không cột giá trị nào của iLIS hay bản sao bị sửa), cập nhật pending_error_count của
// đầu nối và ghi sự kiện kiểm toán vào hộp thư ra trong CÙNG giao dịch (AC-053).
func (s *Store) ResolveSyncError(ctx context.Context, sc Scope, id string, at time.Time, decide Decider, audit AuditBuilder) (SyncError, error) {
	var out SyncError
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		cur, err := scanSyncError(t.QueryRow(ctx, `SELECT `+syncErrorCols+`
			FROM land_parcel.sync_error_queue q WHERE q.id = $1::uuid FOR UPDATE`, id))
		if errors.Is(err, pgx.ErrNoRows) {
			return ErrNotFound
		}
		if err != nil {
			return fmt.Errorf("khoá bản ghi lỗi đồng bộ: %w", err)
		}
		r, err := decide(cur)
		if err != nil {
			return err
		}
		if r.AuditLogID == "" {
			return errors.New("thiếu id dòng nhật ký quyết định (resolution_audit_log_id)")
		}
		// Mọi quyết định đều đóng bản ghi (resolved hoặc ignored, docs/04 QT-I8): đặt resolved_at.
		out, err = scanSyncError(t.QueryRow(ctx, `UPDATE land_parcel.sync_error_queue q
			SET status = $2::land_parcel.sync_error_status, resolution_action = $3, resolution_note = $4,
			    resolved_by = $5::uuid, resolved_at = $6, resolution_audit_log_id = $8::uuid, version = q.version + 1
			WHERE q.id = $1::uuid AND q.version = $7 RETURNING `+syncErrorCols,
			cur.ID, r.Status, r.Action, r.Note, sc.OfficerID, at, cur.Version, r.AuditLogID))
		if err != nil {
			return fmt.Errorf("ghi phán quyết lỗi đồng bộ: %w", err)
		}
		if err := recountPending(ctx, t, out.EndpointCode); err != nil {
			return err
		}
		evs, err := audit(out)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, evs...)
	})
	return out, err
}
