package store

import (
	"context"
	"fmt"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// maxLastErrorLen giới hạn độ dài last_error.
const maxLastErrorLen = 500

// RelayBatch khoá tối đa limit sự kiện chưa phát (FOR UPDATE SKIP LOCKED, nhiều bản sao service
// chạy song song không phát trùng), phát theo thứ tự tạo, đánh dấu đã phát. Gặp lỗi phát thì
// ghi publish_attempts, last_error và dừng lô để giữ thứ tự. Trả số sự kiện đã phát.
// publish trả lỗi thì sự kiện ở lại hộp thư ra.
func (s *Store) RelayBatch(ctx context.Context, limit int, publish func(context.Context, events.Outbox) error) (int, error) {
	published := 0
	err := s.tx(ctx, func(t pgx.Tx) error {
		rows, err := t.Query(ctx, `SELECT id::text, event_name, event_version, aggregate_type, aggregate_id,
			occurred_at, actor_kind, actor_id::text, actor_label, request_id, traceparent, payload
			FROM land_parcel.integration_outbox_event WHERE published_at IS NULL
			ORDER BY created_at, id LIMIT $1 FOR UPDATE SKIP LOCKED`, limit)
		if err != nil {
			return fmt.Errorf("đọc hộp thư ra: %w", err)
		}
		var batch []events.Outbox
		for rows.Next() {
			var e events.Outbox
			var payload []byte
			if err := rows.Scan(&e.ID, &e.EventName, &e.EventVersion, &e.AggregateType, &e.AggregateID,
				&e.OccurredAt, &e.ActorKind, &e.ActorID, &e.ActorLabel, &e.RequestID, &e.Traceparent, &payload); err != nil {
				rows.Close()
				return fmt.Errorf("đọc dòng hộp thư ra: %w", err)
			}
			e.Payload = payload
			batch = append(batch, e)
		}
		rows.Close()
		if err := rows.Err(); err != nil {
			return fmt.Errorf("đọc hộp thư ra: %w", err)
		}
		for _, e := range batch {
			if perr := publish(ctx, e); perr != nil {
				msg := perr.Error()
				if len(msg) > maxLastErrorLen {
					msg = msg[:maxLastErrorLen]
				}
				if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_outbox_event
					SET publish_attempts = LEAST(publish_attempts + 1, 32767), last_error = $2 WHERE id = $1`, e.ID, msg); err != nil {
					return fmt.Errorf("ghi lỗi phát: %w", err)
				}
				return nil
			}
			if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_outbox_event
				SET published_at = now(), publish_attempts = LEAST(publish_attempts + 1, 32767), last_error = NULL
				WHERE id = $1`, e.ID); err != nil {
				return fmt.Errorf("đánh dấu đã phát: %w", err)
			}
			published++
		}
		return nil
	})
	return published, err
}
