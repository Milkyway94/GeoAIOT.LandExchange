package store

import (
	"context"
	"fmt"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/notification/internal/outbox"
)

const maxLastErrorLen = 1000

const insertOutboxSQL = `INSERT INTO notification.outbox_event
  (id, event_name, event_version, aggregate_type, aggregate_id, occurred_at,
   actor_kind, actor_id, actor_label, request_id, traceparent, payload)
VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)`

func insertOutbox(ctx context.Context, t pgx.Tx, evs ...outbox.Event) error {
	for _, e := range evs {
		if _, err := t.Exec(ctx, insertOutboxSQL, e.ID, e.EventName, e.EventVersion, e.AggregateType,
			e.AggregateID, e.OccurredAt, e.ActorKind, e.ActorID, e.ActorLabel, e.RequestID,
			e.Traceparent, []byte(e.Payload)); err != nil {
			return fmt.Errorf("ghi outbox %s: %w", e.EventName, err)
		}
	}
	return nil
}

// RelayBatch khoá tối đa limit sự kiện chưa phát (SKIP LOCKED), phát lần lượt; lỗi phát thì ghi
// last_error và dừng lô (giữ thứ tự).
func (s *Store) RelayBatch(ctx context.Context, limit int, publish func(context.Context, outbox.Event) error) (int, error) {
	published := 0
	err := pgx.BeginFunc(ctx, s.pool, func(t pgx.Tx) error {
		rows, err := t.Query(ctx, `SELECT id::text, event_name, event_version, aggregate_type, aggregate_id,
			occurred_at, actor_kind, actor_id::text, actor_label, request_id, traceparent, payload
			FROM notification.outbox_event WHERE published_at IS NULL
			ORDER BY created_at, id LIMIT $1 FOR UPDATE SKIP LOCKED`, limit)
		if err != nil {
			return fmt.Errorf("đọc hộp thư ra: %w", err)
		}
		var batch []outbox.Event
		for rows.Next() {
			var e outbox.Event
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
				if _, err := t.Exec(ctx, `UPDATE notification.outbox_event
					SET publish_attempts = LEAST(publish_attempts + 1, 32767), last_error = $2 WHERE id = $1`, e.ID, msg); err != nil {
					return fmt.Errorf("ghi lỗi phát: %w", err)
				}
				return nil
			}
			if _, err := t.Exec(ctx, `UPDATE notification.outbox_event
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
