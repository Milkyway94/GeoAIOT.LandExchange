package rabbitmq

import (
	"context"
	"errors"
	"fmt"
	"log/slog"

	amqp "github.com/rabbitmq/amqp091-go"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/trace"

	"gddd-cantho/libs/go/dedup"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/libs/go/retry"
)

// Delivery là tác vụ nhận được, đã tách khỏi amqp.Delivery.
type Delivery struct {
	MessageID  string
	Type       string
	RoutingKey string
	Body       []byte
	// Attempt là lần giao thứ mấy (bắt đầu từ 1), tính từ header x-delivery-count.
	Attempt int
}

// TaskHandler xử lý tác vụ. Trả retry.Permanent(err) để vào dead letter ngay.
type TaskHandler func(ctx context.Context, d Delivery) error

// ConsumerConfig cấu hình Consumer.
type ConsumerConfig struct {
	Queue   string
	Service string
	Handler TaskHandler
	// Dedup khử trùng theo message_id (QT-E1). Bắt buộc.
	Dedup dedup.Store
	// Prefetch là số tác vụ chưa xác nhận tối đa; 0 là 1.
	Prefetch int
	// Backoff trước khi trả tác vụ lỗi về hàng đợi. CẦN CHỐT: EV-04 — nil là trả ngay.
	Backoff retry.Backoff
	Logger  *slog.Logger
}

// ConsumeChannel là phần của *amqp.Channel mà Consumer dùng.
type ConsumeChannel interface {
	Qos(prefetchCount, prefetchSize int, global bool) error
	ConsumeWithContext(ctx context.Context, queue, consumer string, autoAck, exclusive, noLocal, noWait bool, args amqp.Table) (<-chan amqp.Delivery, error)
}

// Acknowledger là phần xác nhận của một amqp.Delivery (dễ giả lập khi kiểm thử).
type Acknowledger interface {
	Ack(multiple bool) error
	Nack(multiple, requeue bool) error
}

// Consumer tiêu thụ tác vụ từ một hàng đợi. Giới hạn giao lại thực thi ở hai lớp: broker
// (quorum queue x-delivery-limit) và thư viện (lần giao vượt DeliveryLimit+1 thì nack không
// requeue), để giới hạn vẫn đúng khi hàng đợi được khai báo sai.
type Consumer struct {
	cfg    ConsumerConfig
	ch     ConsumeChannel
	tracer trace.Tracer
}

// NewConsumer dựng Consumer.
func NewConsumer(ch ConsumeChannel, cfg ConsumerConfig) (*Consumer, error) {
	if ch == nil || cfg.Queue == "" || cfg.Service == "" || cfg.Handler == nil || cfg.Dedup == nil {
		return nil, errors.New("rabbitmq: Consumer cần kênh, Queue, Service, Handler và Dedup")
	}
	if cfg.Prefetch <= 0 {
		cfg.Prefetch = 1
	}
	if cfg.Logger == nil {
		cfg.Logger = slog.Default()
	}
	return &Consumer{cfg: cfg, ch: ch, tracer: otel.Tracer("gddd-cantho/libs/go/rabbitmq")}, nil
}

// ErrChannelClosed báo kênh hoặc kết nối đóng; service cần kết nối lại.
var ErrChannelClosed = errors.New("rabbitmq: kênh tiêu thụ đã đóng")

// Run tiêu thụ đến khi ctx huỷ (trả nil) hoặc kênh đóng (trả ErrChannelClosed).
func (c *Consumer) Run(ctx context.Context) error {
	if err := c.ch.Qos(c.cfg.Prefetch, 0, false); err != nil {
		return fmt.Errorf("rabbitmq qos: %w", err)
	}
	deliveries, err := c.ch.ConsumeWithContext(ctx, c.cfg.Queue, c.cfg.Service, false, false, false, false, nil)
	if err != nil {
		return fmt.Errorf("rabbitmq consume %s: %w", c.cfg.Queue, err)
	}
	for {
		select {
		case <-ctx.Done():
			return nil
		case d, ok := <-deliveries:
			if !ok {
				if ctx.Err() != nil {
					return nil
				}
				return ErrChannelClosed
			}
			if err := c.Handle(ctx, d, d); err != nil {
				return err
			}
		}
	}
}

// attemptOf đọc x-delivery-count (số lần giao trước đó không thành công) của quorum queue.
func attemptOf(d amqp.Delivery) int {
	switch v := d.Headers["x-delivery-count"].(type) {
	case int64:
		return int(v) + 1
	case int32:
		return int(v) + 1
	case int:
		return v + 1
	}
	if d.Redelivered {
		return 2
	}
	return 1
}

// Handle xử lý một tác vụ và xác nhận với broker. Trả lỗi chỉ khi không xác nhận được.
func (c *Consumer) Handle(ctx context.Context, d amqp.Delivery, ack Acknowledger) error {
	ctx = otel.GetTextMapPropagator().Extract(ctx, tableCarrier(d.Headers))
	ctx, span := c.tracer.Start(ctx, "consume "+c.cfg.Queue, trace.WithSpanKind(trace.SpanKindConsumer),
		trace.WithAttributes(attribute.String("messaging.system", "rabbitmq"),
			attribute.String("messaging.destination.name", c.cfg.Queue)))
	defer span.End()
	if id, ok := d.Headers[requestid.MessageHeader].(string); ok && requestid.Valid(id) {
		ctx = requestid.With(ctx, id)
	}
	del := Delivery{MessageID: d.MessageId, Type: d.Type, RoutingKey: d.RoutingKey, Body: d.Body, Attempt: attemptOf(d)}
	log := c.cfg.Logger.With(slog.String("queue", c.cfg.Queue), slog.String("message_id", d.MessageId), slog.Int("attempt", del.Attempt))

	if d.MessageId == "" {
		log.ErrorContext(ctx, "tác vụ thiếu message_id, chuyển vào dead letter")
		return wrapAck(ack.Nack(false, false))
	}
	if del.Attempt > DeliveryLimit+1 {
		log.ErrorContext(ctx, "tác vụ vượt giới hạn giao lại, chuyển vào dead letter (QT-E2)")
		return wrapAck(ack.Nack(false, false))
	}
	seen, err := c.cfg.Dedup.Seen(ctx, d.MessageId)
	if err != nil {
		log.ErrorContext(ctx, "không đọc được kho khử trùng, trả tác vụ về hàng đợi", slog.String("error", err.Error()))
		return wrapAck(ack.Nack(false, true))
	}
	if seen {
		log.DebugContext(ctx, "bỏ qua tác vụ đã xử lý (QT-E1)")
		return wrapAck(ack.Ack(false))
	}

	herr := c.cfg.Handler(ctx, del)
	switch {
	case herr == nil:
		if err := c.cfg.Dedup.MarkDone(ctx, d.MessageId); err != nil {
			log.WarnContext(ctx, "không ghi được khoá khử trùng", slog.String("error", err.Error()))
		}
		return wrapAck(ack.Ack(false))
	case retry.IsPermanent(herr) || del.Attempt >= DeliveryLimit+1:
		log.ErrorContext(ctx, "tác vụ lỗi, chuyển vào dead letter (QT-E2)", slog.String("error", herr.Error()))
		return wrapAck(ack.Nack(false, false))
	default:
		log.WarnContext(ctx, "tác vụ lỗi, trả về hàng đợi để giao lại", slog.String("error", herr.Error()))
		if err := retry.Wait(ctx, c.cfg.Backoff, del.Attempt); err != nil {
			// Dừng giữa chừng: trả về hàng đợi để không mất tác vụ.
			return wrapAck(ack.Nack(false, true))
		}
		return wrapAck(ack.Nack(false, true))
	}
}

func wrapAck(err error) error {
	if err != nil {
		return fmt.Errorf("rabbitmq xác nhận: %w", err)
	}
	return nil
}
