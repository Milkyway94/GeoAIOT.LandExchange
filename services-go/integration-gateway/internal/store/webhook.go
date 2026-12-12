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

// WebhookReceipt là một thông báo webhook đã xác minh cần ghi biên nhận.
type WebhookReceipt struct {
	Endpoint   string
	WebhookRef string
	// PayloadMasked là nội dung ĐÃ CHE (chk_iwr_masking: masking_applied = true). Không truyền
	// nội dung thô vào đây.
	PayloadMasked json.RawMessage
	RequestID     string
	// JobType, Trigger là phiên đồng bộ xếp khi thông báo mới.
	JobType string
	Trigger string
	At      time.Time
}

// WebhookResult là kết quả ghi biên nhận.
type WebhookResult struct {
	ReceiptID string
	SyncJobID string // rỗng khi trùng
	Duplicate bool
}

// ReceiveWebhook ghi integration_webhook_receipt theo UNIQUE (endpoint_code, webhook_ref)
// (QT-W2) và xếp phiên đồng bộ trong cùng giao dịch (QT-W3). Thông báo trùng webhook_ref không
// tạo phiên mới, trả Duplicate = true.
func (s *Store) ReceiveWebhook(ctx context.Context, in WebhookReceipt) (WebhookResult, error) {
	var r WebhookResult
	err := s.tx(ctx, func(t pgx.Tx) error {
		id := events.NewID()
		err := t.QueryRow(ctx, `INSERT INTO land_parcel.integration_webhook_receipt
			(id, endpoint_code, webhook_ref, received_at, payload_masked, masking_applied, request_id)
			VALUES ($1, $2, $3, $4, $5, true, $6)
			ON CONFLICT (endpoint_code, webhook_ref) DO NOTHING RETURNING id::text`,
			id, in.Endpoint, in.WebhookRef, in.At, []byte(in.PayloadMasked), nullable(in.RequestID)).Scan(&r.ReceiptID)
		if errors.Is(err, pgx.ErrNoRows) {
			r.Duplicate = true
			return t.QueryRow(ctx, `SELECT id::text FROM land_parcel.integration_webhook_receipt
				WHERE endpoint_code = $1 AND webhook_ref = $2`, in.Endpoint, in.WebhookRef).Scan(&r.ReceiptID)
		}
		if err != nil {
			return fmt.Errorf("ghi biên nhận webhook: %w", err)
		}
		if r.SyncJobID, _, err = enqueueJob(ctx, t, in.Endpoint, in.JobType, in.Trigger); err != nil {
			return err
		}
		if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_webhook_receipt SET processed_at = $2,
			version = version + 1 WHERE id = $1`, r.ReceiptID, in.At); err != nil {
			return fmt.Errorf("đánh dấu đã xử lý biên nhận webhook: %w", err)
		}
		return nil
	})
	return r, err
}
