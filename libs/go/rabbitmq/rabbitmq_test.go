package rabbitmq

import (
	"context"
	"errors"
	"os"
	"slices"
	"testing"

	amqp "github.com/rabbitmq/amqp091-go"
	"gopkg.in/yaml.v3"

	"gddd-cantho/libs/go/dedup"
	"gddd-cantho/libs/go/retry"
)

type rabbitYAML struct {
	Exchanges []struct {
		Name    string `yaml:"name"`
		Type    string `yaml:"type"`
		Durable bool   `yaml:"durable"`
	} `yaml:"exchanges"`
	ConsumerPolicy struct {
		DedupKey      string `yaml:"dedup_key"`
		DedupTTLHours int    `yaml:"dedup_ttl_hours"`
		MaxRetries    int    `yaml:"max_retries"`
		QueueType     string `yaml:"queue_type"`
		DeliveryLimit int    `yaml:"delivery_limit"`
	} `yaml:"consumer_policy"`
	Queues []struct {
		Name               string   `yaml:"name"`
		Exchange           string   `yaml:"exchange"`
		Durable            bool     `yaml:"durable"`
		DeadLetterExchange *string  `yaml:"dead_letter_exchange"`
		Bindings           []string `yaml:"bindings"`
	} `yaml:"queues"`
}

// Khai báo của thư viện phải khớp từng dòng contracts/events/rabbitmq.yaml.
func TestTopologyMatchesContract(t *testing.T) {
	raw, err := os.ReadFile("../../../contracts/events/rabbitmq.yaml")
	if err != nil {
		t.Fatal(err)
	}
	var c rabbitYAML
	if err := yaml.Unmarshal(raw, &c); err != nil {
		t.Fatal(err)
	}
	top := DefaultTopology()
	if len(top.Exchanges) != len(c.Exchanges) {
		t.Fatalf("số exchange %d, hợp đồng %d", len(top.Exchanges), len(c.Exchanges))
	}
	for i, ex := range c.Exchanges {
		got := top.Exchanges[i]
		if got.Name != ex.Name || got.Kind != ex.Type || got.Durable != ex.Durable {
			t.Errorf("exchange %d: %+v, hợp đồng %+v", i, got, ex)
		}
	}
	if len(top.Queues) != len(c.Queues) {
		t.Fatalf("số hàng đợi %d, hợp đồng %d", len(top.Queues), len(c.Queues))
	}
	for i, q := range c.Queues {
		got := top.Queues[i]
		dlx := ""
		if q.DeadLetterExchange != nil {
			dlx = *q.DeadLetterExchange
		}
		if got.Name != q.Name || got.Exchange != q.Exchange || got.DeadLetterExchange != dlx || !slices.Equal(got.Bindings, q.Bindings) || !q.Durable {
			t.Errorf("hàng đợi %s: %+v, hợp đồng %+v", q.Name, got, q)
		}
	}
	p := c.ConsumerPolicy
	if p.DeliveryLimit != DeliveryLimit || p.MaxRetries != retry.MaxRetries || p.QueueType != "quorum" || p.DedupKey != "event_id" || p.DedupTTLHours != 24 {
		t.Errorf("consumer_policy đổi, cần cập nhật thư viện: %+v", p)
	}
}

type recordingDeclarer struct {
	queues map[string]amqp.Table
	binds  []string
}

func (r *recordingDeclarer) ExchangeDeclare(string, string, bool, bool, bool, bool, amqp.Table) error {
	return nil
}

func (r *recordingDeclarer) QueueDeclare(name string, _, _, _, _ bool, args amqp.Table) (amqp.Queue, error) {
	r.queues[name] = args
	return amqp.Queue{Name: name}, nil
}

func (r *recordingDeclarer) QueueBind(name, key, exchange string, _ bool, _ amqp.Table) error {
	r.binds = append(r.binds, exchange+"->"+name+":"+key)
	return nil
}

func TestDeclareArgs(t *testing.T) {
	r := &recordingDeclarer{queues: map[string]amqp.Table{}}
	if err := Declare(r, DefaultTopology()); err != nil {
		t.Fatal(err)
	}
	zalo := r.queues["notification.dispatch.zalo"]
	if zalo["x-queue-type"] != "quorum" || zalo["x-dead-letter-exchange"] != "gddd.dlx" || zalo["x-delivery-limit"] != DeliveryLimit {
		t.Errorf("tham số hàng đợi tác vụ sai: %v", zalo)
	}
	dlq := r.queues[DeadLetterQueue]
	if _, ok := dlq["x-dead-letter-exchange"]; ok {
		t.Errorf("hàng đợi dead letter không được có dead letter exchange: %v", dlq)
	}
	if !slices.Contains(r.binds, "gddd.dlx->gddd.tasks.dlq:#") {
		t.Errorf("thiếu liên kết dead letter: %v", r.binds)
	}
}

type fakeAck struct{ acked, requeued, dead int }

func (f *fakeAck) Ack(bool) error { f.acked++; return nil }
func (f *fakeAck) Nack(_ bool, requeue bool) error {
	if requeue {
		f.requeued++
	} else {
		f.dead++
	}
	return nil
}

func newTestConsumer(t *testing.T, h TaskHandler) *Consumer {
	t.Helper()
	c, err := NewConsumer(nopChannel{}, ConsumerConfig{Queue: "notification.dispatch.sms", Service: "notification-service", Handler: h, Dedup: dedup.NewMemory()})
	if err != nil {
		t.Fatal(err)
	}
	return c
}

type nopChannel struct{}

func (nopChannel) Qos(int, int, bool) error { return nil }
func (nopChannel) ConsumeWithContext(context.Context, string, string, bool, bool, bool, bool, amqp.Table) (<-chan amqp.Delivery, error) {
	return nil, errors.New("không dùng")
}

const msgID = "0193b8a4-7c1e-7d2a-9f3b-1a2b3c4d5e6f"

func delivery(deliveryCount int64) amqp.Delivery {
	d := amqp.Delivery{MessageId: msgID, RoutingKey: "sms", Headers: amqp.Table{}}
	if deliveryCount > 0 {
		d.Headers["x-delivery-count"] = deliveryCount
		d.Redelivered = true
	}
	return d
}

func TestHandleOutcomes(t *testing.T) {
	ctx := context.Background()
	tests := []struct {
		name          string
		d             amqp.Delivery
		err           error
		ack, req, dlx int
	}{
		{"thành công", delivery(0), nil, 1, 0, 0},
		{"lỗi tạm thời thì trả về hàng đợi", delivery(0), errors.New("x"), 0, 1, 0},
		{"lỗi ở lần giao cuối thì vào dead letter", delivery(DeliveryLimit), errors.New("x"), 0, 0, 1},
		{"lỗi permanent vào dead letter ngay", delivery(0), retry.Permanent(errors.New("x")), 0, 0, 1},
		{"vượt giới hạn không gọi handler", delivery(DeliveryLimit + 1), nil, 0, 0, 1},
		{"thiếu message_id", amqp.Delivery{}, nil, 0, 0, 1},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			c := newTestConsumer(t, func(context.Context, Delivery) error { return tc.err })
			a := &fakeAck{}
			if err := c.Handle(ctx, tc.d, a); err != nil {
				t.Fatal(err)
			}
			if a.acked != tc.ack || a.requeued != tc.req || a.dead != tc.dlx {
				t.Fatalf("ack=%d requeue=%d dead=%d, muốn %d %d %d", a.acked, a.requeued, a.dead, tc.ack, tc.req, tc.dlx)
			}
		})
	}
}

func TestHandleDeduplicates(t *testing.T) {
	calls := 0
	c := newTestConsumer(t, func(context.Context, Delivery) error { calls++; return nil })
	for i := 0; i < 3; i++ {
		a := &fakeAck{}
		if err := c.Handle(context.Background(), delivery(0), a); err != nil || a.acked != 1 {
			t.Fatalf("lần %d: %v %+v", i, err, a)
		}
	}
	if calls != 1 {
		t.Fatalf("QT-E1: handler chạy %d lần", calls)
	}
}

func TestAttemptOf(t *testing.T) {
	if attemptOf(delivery(0)) != 1 || attemptOf(delivery(3)) != 4 {
		t.Fatal("tính lần giao sai")
	}
	if attemptOf(amqp.Delivery{Redelivered: true}) != 2 {
		t.Fatal("redelivered không có header phải là lần 2")
	}
}

func TestPublisherRejectsBadMessageID(t *testing.T) {
	p := &Publisher{}
	if err := p.Publish(context.Background(), "sms", Task{MessageID: "không-phải-uuid"}); err == nil {
		t.Fatal("MessageID sai phải lỗi")
	}
	if _, err := NewPublisher(nil); err == nil {
		t.Fatal("kênh nil phải lỗi")
	}
	if _, err := NewConsumer(nopChannel{}, ConsumerConfig{Queue: "q"}); err == nil {
		t.Fatal("thiếu cấu hình phải lỗi")
	}
}
