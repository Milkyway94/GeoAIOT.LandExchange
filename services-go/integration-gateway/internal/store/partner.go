package store

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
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
	HTTPStatus    int
	Latency       time.Duration
	At            time.Time
}

// ReceivePartnerWebhook ghi integration_webhook_receipt theo UNIQUE (endpoint_code, webhook_ref) (QT-W2) và một dòng
// integration_call_log chiều inbound trong cùng giao dịch. Biên nhận để processed_at rỗng: chuyển kết quả cho
// transaction-service cần hợp đồng sự kiện hoặc gRPC chưa có (báo cáo T3.1, mục Cần sửa hợp đồng); biên nhận chờ là
// hàng đợi để không mất thông báo. Trả duplicate = true khi đã có biên nhận cùng mã.
func (s *Store) ReceivePartnerWebhook(ctx context.Context, in PartnerReceipt) (receiptID string, duplicate bool, err error) {
	err = s.tx(ctx, func(t pgx.Tx) error {
		id := events.NewID()
		e := t.QueryRow(ctx, `INSERT INTO land_parcel.integration_webhook_receipt
			(id, endpoint_code, webhook_ref, received_at, payload_masked, masking_applied, request_id)
			VALUES ($1, $2, $3, $4, $5, true, $6)
			ON CONFLICT (endpoint_code, webhook_ref) DO NOTHING RETURNING id::text`,
			id, in.Endpoint, in.WebhookRef, in.At, []byte(in.PayloadMasked), nullable(in.RequestID)).Scan(&receiptID)
		result := "ok"
		if errors.Is(e, pgx.ErrNoRows) {
			duplicate, result = true, "duplicate"
			if e = t.QueryRow(ctx, `SELECT id::text FROM land_parcel.integration_webhook_receipt
				WHERE endpoint_code = $1 AND webhook_ref = $2`, in.Endpoint, in.WebhookRef).Scan(&receiptID); e != nil {
				return fmt.Errorf("đọc biên nhận trùng: %w", e)
			}
		} else if e != nil {
			return fmt.Errorf("ghi biên nhận webhook: %w", e)
		}
		return insertInbound(ctx, t, InboundCall{Endpoint: in.Endpoint, Operation: in.Operation, PathMasked: in.PathMasked,
			HTTPStatus: in.HTTPStatus, ResultCode: result, Latency: in.Latency, TraceID: in.TraceID, RequestID: in.RequestID, At: in.At})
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
	At         time.Time
}

// RecordInbound ghi một lời gọi vào bị từ chối (sai chữ ký, sai lược đồ) vào integration_call_log.
func (s *Store) RecordInbound(ctx context.Context, in InboundCall) error {
	return s.tx(ctx, func(t pgx.Tx) error { return insertInbound(ctx, t, in) })
}

func insertInbound(ctx context.Context, t pgx.Tx, in InboundCall) error {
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
		 error_class, latency_ms, retry_count, trace_id, request_id, masking_applied, payload_capture)
		VALUES ($1, $2, $3, $4, 'inbound', 'POST', $5, $6, $7, $8, $9, 0, $10, $11, true, 'none')`,
		events.NewID(), in.At, in.Endpoint, in.Operation, in.PathMasked, status, in.ResultCode, nullable(in.ErrorClass),
		max(in.Latency.Milliseconds(), 0), trace, nullable(in.RequestID))
	if err != nil {
		return fmt.Errorf("ghi nhật ký gọi kết nối chiều vào: %w", err)
	}
	return nil
}
