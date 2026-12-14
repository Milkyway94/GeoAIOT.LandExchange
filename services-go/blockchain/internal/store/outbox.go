package store

import (
	"context"
	"encoding/json"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/libs/go/kafka"
)

// Outbox là một dòng blockchain.outbox_event.
type Outbox struct {
	ID            string
	EventName     string
	EventVersion  int
	AggregateType string
	AggregateID   string
	OccurredAt    time.Time
	ActorKind     string
	ActorID       *string
	ActorLabel    string
	RequestID     *string
	Traceparent   *string
	Payload       json.RawMessage
}

// SystemActorLabel là nhãn tác nhân của sự kiện và dòng nhật ký do chính service sinh (QT-AA1: hệ thống là
// "Hệ thống" hoặc tên tác vụ nền).
const SystemActorLabel = "Hệ thống ghi mốc sổ cái"

const systemActorLabel = SystemActorLabel

func systemEvent(name, aggType, aggID string, at time.Time, payload []byte) Outbox {
	return Outbox{ID: kafka.NewEventID(), EventName: name, EventVersion: 1, AggregateType: aggType,
		AggregateID: aggID, OccurredAt: at, ActorKind: "system", ActorLabel: systemActorLabel, Payload: payload}
}

func insertOutbox(ctx context.Context, t pgx.Tx, evs ...Outbox) error {
	for _, e := range evs {
		if _, err := t.Exec(ctx, `INSERT INTO blockchain.outbox_event
			(id, event_name, event_version, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_id,
			 actor_label, request_id, traceparent, payload)
			VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)`,
			e.ID, e.EventName, e.EventVersion, e.AggregateType, e.AggregateID, e.OccurredAt, e.ActorKind,
			e.ActorID, e.ActorLabel, e.RequestID, e.Traceparent, []byte(e.Payload)); err != nil {
			return fmt.Errorf("ghi outbox %s: %w", e.EventName, err)
		}
	}
	return nil
}

// InsertOutbox ghi sự kiện độc lập (ví dụ cảnh báo bảo mật) trong một giao dịch.
func (s *Store) InsertOutbox(ctx context.Context, evs ...Outbox) error {
	return s.tx(ctx, func(t pgx.Tx) error { return insertOutbox(ctx, t, evs...) })
}

// InsertOutboxOnce ghi một sự kiện có event_id cố định (UUIDv5, ví dụ ledger_unknown_anchor); đã có dòng
// cùng id thì không ghi lại và trả inserted=false. Bên tiêu thụ còn khử trùng theo event_id.
func (s *Store) InsertOutboxOnce(ctx context.Context, e Outbox) (bool, error) {
	var inserted bool
	err := s.tx(ctx, func(t pgx.Tx) error {
		tag, err := t.Exec(ctx, `INSERT INTO blockchain.outbox_event
			(id, event_name, event_version, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_id,
			 actor_label, request_id, traceparent, payload)
			VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12) ON CONFLICT (id) DO NOTHING`,
			e.ID, e.EventName, e.EventVersion, e.AggregateType, e.AggregateID, e.OccurredAt, e.ActorKind,
			e.ActorID, e.ActorLabel, e.RequestID, e.Traceparent, []byte(e.Payload))
		if err != nil {
			return fmt.Errorf("ghi outbox %s: %w", e.EventName, err)
		}
		inserted = tag.RowsAffected() == 1
		return nil
	})
	return inserted, err
}

// NewSystemEvent dựng sự kiện do service sinh (tác nhân system).
func NewSystemEvent(name, aggType, aggID string, at time.Time, payload []byte) Outbox {
	return systemEvent(name, aggType, aggID, at, payload)
}

// RelayBatch khoá tối đa limit sự kiện chưa phát (FOR UPDATE SKIP LOCKED), phát theo thứ tự tạo,
// đánh dấu đã phát. Lỗi phát thì ghi publish_attempts, last_error và dừng lô để giữ thứ tự.
func (s *Store) RelayBatch(ctx context.Context, limit int, publish func(context.Context, Outbox) error) (int, error) {
	published := 0
	err := s.tx(ctx, func(t pgx.Tx) error {
		rows, err := t.Query(ctx, `SELECT id::text, event_name, event_version, aggregate_type, aggregate_id,
			occurred_at, actor_kind, actor_id::text, actor_label, request_id, traceparent, payload
			FROM blockchain.outbox_event WHERE published_at IS NULL
			ORDER BY created_at, id LIMIT $1 FOR UPDATE SKIP LOCKED`, limit)
		if err != nil {
			return fmt.Errorf("đọc hộp thư ra: %w", err)
		}
		var batch []Outbox
		for rows.Next() {
			var e Outbox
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
			return err
		}
		for _, e := range batch {
			if perr := publish(ctx, e); perr != nil {
				if _, err := t.Exec(ctx, `UPDATE blockchain.outbox_event SET publish_attempts = LEAST(publish_attempts + 1, 32767),
					last_error = $2 WHERE id = $1`, e.ID, clip(perr.Error())); err != nil {
					return fmt.Errorf("ghi lỗi phát: %w", err)
				}
				return nil
			}
			if _, err := t.Exec(ctx, `UPDATE blockchain.outbox_event SET published_at = now(),
				publish_attempts = LEAST(publish_attempts + 1, 32767), last_error = NULL WHERE id = $1`, e.ID); err != nil {
				return fmt.Errorf("đánh dấu đã phát: %w", err)
			}
			published++
		}
		return nil
	})
	return published, err
}
