package store

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// ErrReconcileKeyReused báo request_id đã dùng cho một yêu cầu đối chiếu khác (khác băm thân yêu
// cầu hoặc khác công dân gửi). Tầng gRPC trả ALREADY_EXISTS, ErrorInfo.reason IDEMPOTENCY_KEY_REUSED.
var ErrReconcileKeyReused = errors.New("request_id đã dùng cho một yêu cầu đối chiếu khác")

// reconcileErrorCode là mã lỗi của mục yêu cầu đối chiếu (chk_seq_reconcile_request, land_parcel V009).
const reconcileErrorCode = "e_cert_not_found"

// reconcileMessage là error_message của mục yêu cầu đối chiếu do công dân gửi.
const reconcileMessage = "Công dân yêu cầu đối chiếu Giấy chứng nhận chưa thấy thửa đất trên sàn."

// ReconcileInput là một yêu cầu đối chiếu Giấy chứng nhận của công dân (IlisService.QueueReconcileRequest).
// Các trường đã kiểm dạng ở tầng gRPC.
type ReconcileInput struct {
	Endpoint      string // mã đầu nối (ilis)
	RequestID     string // UUID dạng chuẩn, ghi vào reconcile_request_id
	CitizenID     string // UUID dạng chuẩn, ghi vào requested_by_citizen_id
	PayloadSHA256 []byte // đúng 32 byte, ghi vào request_payload_sha256
	CertificateNo string
	MapSheetNo    string // rỗng khi công dân không khai
	ParcelNo      string // rỗng khi công dân không khai
	AdminUnitCode string // rỗng khi công dân không khai
	Note          string // rỗng khi công dân không khai
	At            time.Time
}

// ReconcileResult là mục sync_error_queue ứng với yêu cầu.
type ReconcileResult struct {
	SyncErrorID string
	Status      string // enum sync_error_status
	Created     bool
}

// QueueReconcileRequest ghi một mục e_cert_not_found cho yêu cầu đối chiếu của công dân, mỗi
// request_id một mục (land_parcel V009). ON CONFLICT liệt kê đủ sáu biểu thức của
// uq_sync_error_target; vì mục luôn có endpoint_code, error_code cố định và parcel_id,
// payment_transaction_id, ilis_parcel_id rỗng, trùng khoá này tương đương trùng request_id.
// Trùng request_id: cùng băm và cùng công dân thì trả mục đã có (Created = false); khác thì
// ErrReconcileKeyReused, không ghi gì. Mục mới phát sync.error_queued và audit.entry_recorded trong
// cùng giao dịch. Chỉ trả kết quả khi giao dịch đã commit.
func (s *Store) QueueReconcileRequest(ctx context.Context, in ReconcileInput) (ReconcileResult, error) {
	var r ReconcileResult
	pv, err := json.Marshal(reconcilePlatformValue(in))
	if err != nil {
		return r, fmt.Errorf("platform_value: %w", err)
	}
	err = s.tx(ctx, func(t pgx.Tx) error {
		row := t.QueryRow(ctx, `INSERT INTO land_parcel.sync_error_queue
			(id, endpoint_code, error_code, error_message, platform_value, first_seen_at, last_seen_at,
			 admin_unit_code, reconcile_request_id, requested_by_citizen_id, request_payload_sha256)
			VALUES ($1, $2, $3, $4, $5, $6, $6, $7, $8, $9, $10)
			ON CONFLICT (endpoint_code, error_code,
			  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
			  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
			  COALESCE(ilis_parcel_id, ''),
			  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid))
			DO NOTHING
			RETURNING id::text, status::text`,
			events.NewID(), in.Endpoint, reconcileErrorCode, reconcileMessage, pv, in.At,
			nullable(strings.TrimSpace(in.AdminUnitCode)), in.RequestID, in.CitizenID, in.PayloadSHA256)
		err := row.Scan(&r.SyncErrorID, &r.Status)
		if errors.Is(err, pgx.ErrNoRows) {
			return existingReconcile(ctx, t, in, &r)
		}
		if err != nil {
			return fmt.Errorf("ghi yêu cầu đối chiếu vào hàng đợi lỗi đồng bộ: %w", err)
		}
		r.Created = true
		return emitReconcileQueued(ctx, t, in, r.SyncErrorID)
	})
	if err != nil {
		return ReconcileResult{}, err
	}
	return r, nil
}

// existingReconcile đọc mục đã có cùng request_id và so băm, công dân.
func existingReconcile(ctx context.Context, t pgx.Tx, in ReconcileInput, r *ReconcileResult) error {
	var (
		sum     []byte
		citizen string
	)
	err := t.QueryRow(ctx, `SELECT id::text, status::text, request_payload_sha256, requested_by_citizen_id::text
		FROM land_parcel.sync_error_queue WHERE reconcile_request_id = $1`, in.RequestID).
		Scan(&r.SyncErrorID, &r.Status, &sum, &citizen)
	if err != nil {
		return fmt.Errorf("đọc yêu cầu đối chiếu đã có: %w", err)
	}
	if !bytes.Equal(sum, in.PayloadSHA256) || citizen != in.CitizenID {
		return ErrReconcileKeyReused
	}
	r.Created = false
	return nil
}

// emitReconcileQueued ghi sync.error_queued và nhật ký kiểm toán của mục mới. Chi tiết nhật ký
// không mang dữ liệu cá nhân dạng rõ (không có ghi chú, không có mã công dân).
func emitReconcileQueued(ctx context.Context, t pgx.Tx, in ReconcileInput, id string) error {
	queued, err := events.NewSyncErrorQueued(ctx, id, reconcileErrorCode, "", 1, in.At)
	if err != nil {
		return err
	}
	audit, err := events.NewAuditEntry(ctx, events.Audit{
		ActionCode:    "sync_error.queue",
		ActionLabel:   "Công dân yêu cầu đối chiếu Giấy chứng nhận, đưa vào hàng đợi lỗi đồng bộ",
		TargetType:    "sync_error_queue",
		TargetID:      id,
		TargetLabel:   "Yêu cầu đối chiếu " + in.RequestID,
		Result:        "needs_review",
		AdminUnitCode: strings.TrimSpace(in.AdminUnitCode),
		Details:       map[string]any{"error_code": reconcileErrorCode, "reconcile_request_id": in.RequestID},
	}, in.At)
	if err != nil {
		return err
	}
	return insertOutbox(ctx, t, queued, audit)
}

// reconcilePlatformValue là nội dung công dân khai, ghi vào platform_value để cán bộ xem ở
// /admin/sync-errors. external_value để rỗng: RPC không gọi iLIS.
// CẦN CHỐT: T2.10d-RECONCILE-VALUE — hợp đồng chưa nói nội dung yêu cầu ghi vào cột nào; tạm ghi
// platform_value với khoá source = citizen_reconcile_request.
func reconcilePlatformValue(in ReconcileInput) map[string]any {
	v := map[string]any{"source": "citizen_reconcile_request", "certificate_no": in.CertificateNo}
	for k, s := range map[string]string{"map_sheet_no": in.MapSheetNo, "parcel_no": in.ParcelNo,
		"admin_unit_code": in.AdminUnitCode, "note": in.Note} {
		if s != "" {
			v[k] = s
		}
	}
	return v
}
