package rabbitmq

import (
	"context"
	"errors"
	"fmt"
	"sync"
	"time"

	"github.com/google/uuid"
	amqp "github.com/rabbitmq/amqp091-go"
	"go.opentelemetry.io/otel"

	"gddd-cantho/libs/go/requestid"
)

// Task là một tác vụ phát lên gddd.tasks.
//
// CẦN CHỐT: rabbitmq.yaml để message_schema: null ("chương 04 chưa định nghĩa thông điệp tác
// vụ gửi thông báo"). Thư viện chỉ quy định phần vỏ AMQP; Body là JSON do service tự định
// nghĩa cho đến khi hợp đồng có schema.
type Task struct {
	// MessageID là khoá khử trùng (dedup_key: event_id), đặt vào thuộc tính message_id của
	// AMQP. Bắt buộc, dạng UUID.
	MessageID string
	// Type là thuộc tính type của AMQP (tên loại tác vụ), không bắt buộc.
	Type string
	Body []byte
}

// ErrUnroutable báo broker không định tuyến được tác vụ tới hàng đợi nào.
var ErrUnroutable = errors.New("rabbitmq: tác vụ không định tuyến được tới hàng đợi nào")

// PublishChannel là phần của *amqp.Channel mà Publisher dùng.
type PublishChannel interface {
	Confirm(noWait bool) error
	NotifyReturn(c chan amqp.Return) chan amqp.Return
	PublishWithDeferredConfirmWithContext(ctx context.Context, exchange, key string, mandatory, immediate bool, msg amqp.Publishing) (*amqp.DeferredConfirmation, error)
}

// Publisher phát tác vụ lên gddd.tasks ở chế độ publisher confirm, mandatory: chỉ trả nil khi
// broker đã nhận và định tuyến được.
type Publisher struct {
	mu      sync.Mutex
	ch      PublishChannel
	returns chan amqp.Return
}

// NewPublisher bật chế độ confirm trên kênh. Kênh dành riêng cho Publisher.
func NewPublisher(ch PublishChannel) (*Publisher, error) {
	if ch == nil {
		return nil, errors.New("rabbitmq: thiếu kênh")
	}
	if err := ch.Confirm(false); err != nil {
		return nil, fmt.Errorf("rabbitmq bật confirm: %w", err)
	}
	returns := ch.NotifyReturn(make(chan amqp.Return, 1))
	return &Publisher{ch: ch, returns: returns}, nil
}

// Publish phát tác vụ với khoá định tuyến routingKey (kênh gửi: zalo, sms, email, in_app).
func (p *Publisher) Publish(ctx context.Context, routingKey string, t Task) error {
	if err := uuid.Validate(t.MessageID); err != nil {
		return fmt.Errorf("rabbitmq: MessageID phải là UUID: %w", err)
	}
	headers := amqp.Table{}
	if id := requestid.From(ctx); id != "" {
		headers[requestid.MessageHeader] = id
	}
	otel.GetTextMapPropagator().Inject(ctx, tableCarrier(headers))
	msg := amqp.Publishing{
		ContentType:  "application/json",
		DeliveryMode: amqp.Persistent,
		MessageId:    t.MessageID,
		Type:         t.Type,
		Timestamp:    time.Now().UTC(),
		Headers:      headers,
		Body:         t.Body,
	}

	p.mu.Lock()
	defer p.mu.Unlock()
	dc, err := p.ch.PublishWithDeferredConfirmWithContext(ctx, TasksExchange, routingKey, true, false, msg)
	if err != nil {
		return fmt.Errorf("rabbitmq publish: %w", err)
	}
	acked, err := dc.WaitContext(ctx)
	if err != nil {
		return fmt.Errorf("rabbitmq chờ confirm: %w", err)
	}
	// Basic.Return đến trước Basic.Ack của cùng thông điệp.
	select {
	case r := <-p.returns:
		return fmt.Errorf("%w: khoá %q (%s)", ErrUnroutable, r.RoutingKey, r.ReplyText)
	default:
	}
	if !acked {
		return errors.New("rabbitmq: broker từ chối tác vụ (nack)")
	}
	return nil
}

// tableCarrier cho propagator OpenTelemetry đọc ghi traceparent trên header AMQP.
type tableCarrier amqp.Table

func (c tableCarrier) Get(key string) string {
	if v, ok := c[key].(string); ok {
		return v
	}
	return ""
}

func (c tableCarrier) Set(key, value string) { c[key] = value }

func (c tableCarrier) Keys() []string {
	out := make([]string, 0, len(c))
	for k := range c {
		out = append(out, k)
	}
	return out
}
