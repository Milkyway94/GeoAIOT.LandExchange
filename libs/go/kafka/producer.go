package kafka

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"strconv"

	"github.com/twmb/franz-go/pkg/kgo"
	"go.opentelemetry.io/otel"
)

// RecordProducer là phần của *kgo.Client mà Producer và Consumer dùng để ghi.
type RecordProducer interface {
	ProduceSync(ctx context.Context, rs ...*kgo.Record) kgo.ProduceResults
}

// ProducerOptions trả tuỳ chọn kgo cho client phát. franz-go bật producer idempotent và
// acks=all mặc định; giữ nguyên.
//
// CẦN CHỐT: EV-02 — số phân vùng, hệ số nhân bản, thời hạn giữ của topic chưa chốt; thư viện
// không tạo topic, việc tạo topic thuộc hạ tầng (infra/).
func ProducerOptions(brokers []string) []kgo.Opt {
	return []kgo.Opt{
		kgo.SeedBrokers(brokers...),
		kgo.RequiredAcks(kgo.AllISRAcks()),
	}
}

// Producer phát sự kiện nghiệp vụ. Dùng trong job outbox của service: đọc outbox_event, dựng
// Envelope với EventID = outbox_event.id, phát, rồi đánh dấu đã phát.
type Producer struct {
	client RecordProducer
}

// NewProducer dựng Producer trên client kgo.
func NewProducer(client RecordProducer) (*Producer, error) {
	if client == nil {
		return nil, errors.New("kafka: thiếu client")
	}
	return &Producer{client: client}, nil
}

// Publish phát env lên topic gddd.domain.<tiền tố> với khoá bản ghi partitionKey (giá trị
// partition_key của sự kiện trong catalog.yaml, dạng chuỗi). Chờ broker xác nhận.
func (p *Producer) Publish(ctx context.Context, partitionKey string, env Envelope) error {
	rec, err := BuildRecord(ctx, partitionKey, env)
	if err != nil {
		return err
	}
	if err := p.client.ProduceSync(ctx, rec).FirstErr(); err != nil {
		return fmt.Errorf("kafka publish %s %s: %w", env.EventName, env.EventID, err)
	}
	return nil
}

// BuildRecord dựng bản ghi Kafka từ vỏ sự kiện: kiểm vỏ, đặt khoá, header truy vết.
func BuildRecord(ctx context.Context, partitionKey string, env Envelope) (*kgo.Record, error) {
	if partitionKey == "" {
		return nil, errors.New("kafka: thiếu khoá phân vùng (partition_key trong catalog.yaml)")
	}
	value, err := json.Marshal(env)
	if err != nil {
		return nil, err
	}
	rec := &kgo.Record{
		Topic: TopicForEvent(env.EventName),
		Key:   []byte(partitionKey),
		Value: value,
		Headers: []kgo.RecordHeader{
			{Key: HeaderEventID, Value: []byte(env.EventID)},
			{Key: HeaderEventName, Value: []byte(env.EventName)},
			{Key: HeaderEventVersion, Value: []byte(strconv.Itoa(env.EventVersion))},
			{Key: HeaderContentType, Value: []byte("application/json")},
		},
	}
	if env.RequestID != nil {
		rec.Headers = append(rec.Headers, kgo.RecordHeader{Key: HeaderRequestID, Value: []byte(*env.RequestID)})
	}
	otel.GetTextMapPropagator().Inject(ctx, &headerCarrier{rec: rec})
	return rec, nil
}

// headerCarrier cho propagator OpenTelemetry đọc ghi traceparent trên header bản ghi.
type headerCarrier struct{ rec *kgo.Record }

func (c *headerCarrier) Get(key string) string {
	for _, h := range c.rec.Headers {
		if h.Key == key {
			return string(h.Value)
		}
	}
	return ""
}

func (c *headerCarrier) Set(key, value string) {
	for i, h := range c.rec.Headers {
		if h.Key == key {
			c.rec.Headers[i].Value = []byte(value)
			return
		}
	}
	c.rec.Headers = append(c.rec.Headers, kgo.RecordHeader{Key: key, Value: []byte(value)})
}

func (c *headerCarrier) Keys() []string {
	out := make([]string, 0, len(c.rec.Headers))
	for _, h := range c.rec.Headers {
		out = append(out, h.Key)
	}
	return out
}
