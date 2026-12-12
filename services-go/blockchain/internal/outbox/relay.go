// Package outbox là job phát blockchain.outbox_event lên Kafka (audit.anchor_confirmed,
// audit.anchor_failed, security.alert_raised) theo libs/go/kafka. Không có cờ nào bỏ qua việc phát;
// Kafka không khả dụng thì sự kiện nằm chờ trong hộp thư ra.
package outbox

import (
	"context"
	"encoding/json"
	"fmt"
	"log/slog"
	"time"

	"go.opentelemetry.io/otel/propagation"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Store là phần store mà relay dùng.
type Store interface {
	RelayBatch(ctx context.Context, limit int, publish func(context.Context, store.Outbox) error) (int, error)
}

// Publisher là phần kafka.Producer mà relay dùng.
type Publisher interface {
	Publish(ctx context.Context, partitionKey string, env kafka.Envelope) error
}

// PartitionKey trả khoá phân vùng theo partition_key của contracts/events/catalog.yaml.
func PartitionKey(name, aggregateID string, payload json.RawMessage) (string, error) {
	field := ""
	switch name {
	case "audit.anchor_confirmed", "audit.anchor_failed":
		field = "anchor_id"
	case "security.alert_raised":
		field = "alert_code"
	default:
		return aggregateID, nil
	}
	var m map[string]any
	if err := json.Unmarshal(payload, &m); err != nil {
		return "", err
	}
	v, ok := m[field].(string)
	if !ok || v == "" {
		return "", fmt.Errorf("%s thiếu payload.%s làm khoá phân vùng", name, field)
	}
	return v, nil
}

// ToEnvelope đổi một dòng hộp thư ra thành vỏ sự kiện (event_id = outbox.id).
func ToEnvelope(e store.Outbox) kafka.Envelope {
	return kafka.Envelope{EventID: e.ID, EventName: e.EventName, EventVersion: e.EventVersion,
		OccurredAt: e.OccurredAt, AggregateType: e.AggregateType, AggregateID: e.AggregateID,
		Actor:     kafka.Actor{Kind: kafka.ActorKind(e.ActorKind), ID: e.ActorID, Label: e.ActorLabel},
		RequestID: e.RequestID, Payload: e.Payload}
}

// PublishOne phát một sự kiện, khôi phục ngữ cảnh truy vết từ cột traceparent.
func PublishOne(ctx context.Context, p Publisher, e store.Outbox) error {
	key, err := PartitionKey(e.EventName, e.AggregateID, e.Payload)
	if err != nil {
		return err
	}
	if e.Traceparent != nil {
		ctx = propagation.TraceContext{}.Extract(ctx, propagation.MapCarrier{"traceparent": *e.Traceparent})
	}
	if err := p.Publish(ctx, key, ToEnvelope(e)); err != nil {
		return fmt.Errorf("phát %s: %w", e.EventName, err)
	}
	return nil
}

// Relay chạy định kỳ.
type Relay struct {
	Store     Store
	Publisher Publisher
	Interval  time.Duration
	BatchSize int
	Logger    *slog.Logger
}

// RunOnce phát đến khi hết sự kiện hoặc gặp lỗi.
func (r *Relay) RunOnce(ctx context.Context) (int, error) {
	total := 0
	for {
		n, err := r.Store.RelayBatch(ctx, r.BatchSize, func(ctx context.Context, e store.Outbox) error {
			return PublishOne(ctx, r.Publisher, e)
		})
		total += n
		if err != nil || n < r.BatchSize {
			return total, err
		}
	}
}

// Run chạy đến khi ctx huỷ.
func (r *Relay) Run(ctx context.Context) error {
	t := time.NewTicker(r.Interval)
	defer t.Stop()
	for {
		if _, err := r.RunOnce(ctx); err != nil && ctx.Err() == nil {
			r.Logger.ErrorContext(ctx, "phát hộp thư ra lỗi", slog.String("error", err.Error()))
		}
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}
