// Package outbox là job phát land_parcel.integration_outbox_event lên Kafka theo
// libs/go/kafka (topic gddd.domain.<tiền tố>, khoá theo partition_key của catalog.yaml). Không
// có cờ nào bỏ qua việc phát; Kafka không khả dụng thì sự kiện nằm chờ trong hộp thư ra.
package outbox

import (
	"context"
	"fmt"
	"log/slog"
	"time"

	"go.opentelemetry.io/otel/propagation"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// Store là phần store mà relay dùng.
type Store interface {
	RelayBatch(ctx context.Context, limit int, publish func(context.Context, events.Outbox) error) (int, error)
}

// Publisher là phần kafka.Producer mà relay dùng.
type Publisher interface {
	Publish(ctx context.Context, partitionKey string, env kafka.Envelope) error
}

// ToEnvelope đổi một dòng hộp thư ra thành vỏ sự kiện (event_id = outbox.id).
func ToEnvelope(e events.Outbox) kafka.Envelope {
	return kafka.Envelope{
		EventID:       e.ID,
		EventName:     e.EventName,
		EventVersion:  e.EventVersion,
		OccurredAt:    e.OccurredAt,
		AggregateType: e.AggregateType,
		AggregateID:   e.AggregateID,
		Actor:         kafka.Actor{Kind: kafka.ActorKind(e.ActorKind), ID: e.ActorID, Label: e.ActorLabel},
		RequestID:     e.RequestID,
		Payload:       e.Payload,
	}
}

// PublishOne phát một sự kiện, khôi phục ngữ cảnh truy vết từ cột traceparent.
func PublishOne(ctx context.Context, p Publisher, e events.Outbox) error {
	key, err := events.PartitionKey(e.EventName, e.AggregateID, e.Payload)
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

// RunOnce phát đến khi hết sự kiện hoặc gặp lỗi phát.
func (r *Relay) RunOnce(ctx context.Context) (int, error) {
	total := 0
	for {
		n, err := r.Store.RelayBatch(ctx, r.BatchSize, func(ctx context.Context, e events.Outbox) error {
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
			r.Logger.ErrorContext(ctx, "phát hộp thư ra lỗi", slog.Any("err", err))
		}
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}
