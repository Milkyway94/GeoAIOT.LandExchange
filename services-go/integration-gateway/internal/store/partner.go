package store

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
)

// PartnerReceipt là một webhook đã xác minh chữ ký từ đối tác có dòng tiền hoặc hồ sơ (payment_gateway, treasury,
// notary), task T3.1.
type PartnerReceipt struct {
	Endpoint   string
	WebhookRef string
	// PayloadMasked là nội dung ĐÃ CHE (chk_iwr_masking). Không truyền nội dung thô.
	PayloadMasked json.RawMessage
	RequestID     string
	TraceID       string
	Operation     string
	PathMasked    string
	// HTTPStatus là mã trả cho lần đến đầu; DuplicateHTTPStatus cho lần đến trùng (QT-W2). Ghi vào nhật ký gọi.
	HTTPStatus          int
	DuplicateHTTPStatus int
	// CaseCode là mã hồ sơ của thông báo nếu có (integration_call_log.case_code); sai dạng thì null.
	CaseCode string
	// Event dựng sự kiện kết quả với receipt_id; nil thì không phát (biên nhận để processed_at rỗng).
	Event   func(receiptID string) (events.Outbox, error)
	Latency time.Duration
	At      time.Time
}

// ReceivePartnerWebhook ghi integration_webhook_receipt theo UNIQUE (endpoint_code, webhook_ref) (QT-W2), sự kiện kết
// quả vào integration_outbox_event và một dòng integration_call_log chiều inbound trong CÙNG giao dịch (QT-W3, QT-W5),
// rồi đặt processed_at. Trả duplicate = true khi đã có biên nhận cùng mã; lần trùng không phát lại sự kiện, trừ biên
// nhận cũ chưa từng phát (processed_at rỗng, ví dụ nhận trước T3.1b): phát một lần rồi đặt processed_at.
func (s *Store) ReceivePartnerWebhook(ctx context.Context, in PartnerReceipt) (receiptID string, duplicate bool, err error) {
	err = s.tx(ctx, func(t pgx.Tx) error {
		id := events.NewID()
		e := t.QueryRow(ctx, `INSERT INTO land_parcel.integration_webhook_receipt
			(id, endpoint_code, webhook_ref, received_at, payload_masked, masking_applied, request_id)
			VALUES ($1, $2, $3, $4, $5, true, $6)
			ON CONFLICT (endpoint_code, webhook_ref) DO NOTHING RETURNING id::text`,
			id, in.Endpoint, in.WebhookRef, in.At, []byte(in.PayloadMasked), nullable(in.RequestID)).Scan(&receiptID)
		result, status, pending := resultcode.OK, in.HTTPStatus, true
		if errors.Is(e, pgx.ErrNoRows) {
			duplicate, result, status = true, resultcode.Duplicate, in.DuplicateHTTPStatus
			var processed *time.Time
			if e = t.QueryRow(ctx, `SELECT id::text, processed_at FROM land_parcel.integration_webhook_receipt
				WHERE endpoint_code = $1 AND webhook_ref = $2 FOR UPDATE`, in.Endpoint, in.WebhookRef).Scan(&receiptID, &processed); e != nil {
				return fmt.Errorf("đọc biên nhận trùng: %w", e)
			}
			pending = processed == nil
		} else if e != nil {
			return fmt.Errorf("ghi biên nhận webhook: %w", e)
		}
		if pending && in.Event != nil {
			ev, err := in.Event(receiptID)
			if err != nil {
				return err
			}
			if err := insertOutbox(ctx, t, ev); err != nil {
				return err
			}
			if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_webhook_receipt SET processed_at = $2,
				version = version + 1 WHERE id = $1`, receiptID, in.At); err != nil {
				return fmt.Errorf("đánh dấu đã xử lý biên nhận webhook: %w", err)
			}
		}
		return insertInbound(ctx, t, InboundCall{Endpoint: in.Endpoint, Operation: in.Operation, PathMasked: in.PathMasked,
			HTTPStatus: status, ResultCode: result, Latency: in.Latency, TraceID: in.TraceID, RequestID: in.RequestID, At: in.At,
			CaseCode: in.CaseCode})
	})
	return receiptID, duplicate, err
}

// InboundCall là một lời gọi vào (webhook) để ghi nhật ký gọi kết nối.
type InboundCall struct {
	Endpoint   string
	Operation  string
	PathMasked string
	HTTPStatus int
	ResultCode string
	ErrorClass string
	Latency    time.Duration
	TraceID    string
	RequestID  string
	// CaseCode là mã hồ sơ nếu có (integration_call_log.case_code); sai dạng thì null.
	CaseCode string
	At       time.Time
}

// RecordInbound ghi một lời gọi vào bị từ chối (sai chữ ký, sai lược đồ) vào integration_call_log.
func (s *Store) RecordInbound(ctx context.Context, in InboundCall) error {
	return s.tx(ctx, func(t pgx.Tx) error { return insertInbound(ctx, t, in) })
}

func insertInbound(ctx context.Context, t pgx.Tx, in InboundCall) error {
	if !resultcode.Valid(in.ResultCode) {
		return fmt.Errorf("result_code %q ngoài danh mục QT-IL10", in.ResultCode)
	}
	trace := in.TraceID
	if trace == "" {
		trace = in.RequestID
	}
	var status *int
	if in.HTTPStatus != 0 {
		status = &in.HTTPStatus
	}
	_, err := t.Exec(ctx, `INSERT INTO land_parcel.integration_call_log
		(id, occurred_at, endpoint_code, operation, direction, http_method, request_path_masked, http_status, result_code,
		 error_class, latency_ms, retry_count, trace_id, request_id, masking_applied, payload_capture, case_code)
		VALUES ($1, $2, $3, $4, 'inbound', 'POST', $5, $6, $7, $8, $9, 0, $10, $11, true, 'none', $12)`,
		events.NewID(), in.At, in.Endpoint, in.Operation, in.PathMasked, status, in.ResultCode, nullable(in.ErrorClass),
		max(in.Latency.Milliseconds(), 0), trace, nullable(in.RequestID), callCaseCode(in.CaseCode))
	if err != nil {
		return fmt.Errorf("ghi nhật ký gọi kết nối chiều vào: %w", err)
	}
	return nil
}
