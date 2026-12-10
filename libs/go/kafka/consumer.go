package kafka

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"strconv"
	"time"

	"github.com/twmb/franz-go/pkg/kgo"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/trace"

	"gddd-cantho/libs/go/dedup"
	gddlog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/libs/go/retry"
)

// Handler xử lý một sự kiện. Trả retry.Permanent(err) khi thử lại vô ích.
type Handler func(ctx context.Context, env Envelope) error

// ConsumerConfig cấu hình Consumer.
type ConsumerConfig struct {
	// Service là tên service tiêu thụ: nhóm tiêu thụ (consumer_group_pattern) và hậu tố topic
	// dead letter gddd.domain.dlt.<service>.
	Service string
	Handler Handler
	// Dedup là kho khử trùng theo event_id (QT-E1). Bắt buộc.
	Dedup dedup.Store
	// MaxRetries mặc định retry.MaxRetries (5, QT-E2).
	MaxRetries int
	// Backoff giữa các lần thử lại. CẦN CHỐT: EV-04 — nil là thử lại ngay.
	Backoff retry.Backoff
	Logger  *slog.Logger
}

// ConsumerOptions trả tuỳ chọn kgo cho client tiêu thụ: nhóm tiêu thụ là tên service, commit
// tay sau khi xử lý xong, chặn rebalance trong lúc xử lý một lượt poll.
func ConsumerOptions(brokers []string, service string, topics ...string) []kgo.Opt {
	return []kgo.Opt{
		kgo.SeedBrokers(brokers...),
		kgo.ConsumerGroup(service),
		kgo.ConsumeTopics(topics...),
		kgo.DisableAutoCommit(),
		kgo.BlockRebalanceOnPoll(),
		kgo.RequiredAcks(kgo.AllISRAcks()),
	}
}

// PollingClient là phần của *kgo.Client mà Consumer.Run dùng.
type PollingClient interface {
	RecordProducer
	PollFetches(ctx context.Context) kgo.Fetches
	CommitRecords(ctx context.Context, rs ...*kgo.Record) error
	AllowRebalance()
}

// Consumer tiêu thụ sự kiện: khử trùng theo event_id, thử lại tối đa MaxRetries lần, quá số
// đó thì chuyển nguyên bản ghi sang topic dead letter của service. Không bỏ thông điệp: ghi
// dead letter lỗi thì không commit và Run trả lỗi để service khởi động lại.
type Consumer struct {
	cfg    ConsumerConfig
	client PollingClient
	tracer trace.Tracer
}

// NewConsumer dựng Consumer. client phải dựng với ConsumerOptions.
func NewConsumer(client PollingClient, cfg ConsumerConfig) (*Consumer, error) {
	if client == nil || cfg.Service == "" || cfg.Handler == nil || cfg.Dedup == nil {
		return nil, errors.New("kafka: Consumer cần client, Service, Handler và Dedup")
	}
	if cfg.MaxRetries <= 0 {
		cfg.MaxRetries = retry.MaxRetries
	}
	if cfg.Logger == nil {
		cfg.Logger = slog.Default()
	}
	return &Consumer{cfg: cfg, client: client, tracer: otel.Tracer("gddd-cantho/libs/go/kafka")}, nil
}

// Run lặp poll và xử lý đến khi ctx huỷ (trả nil) hoặc gặp lỗi không xử lý được.
func (c *Consumer) Run(ctx context.Context) error {
	for {
		stop, err := c.pollOnce(ctx)
		if stop || err != nil {
			return err
		}
	}
}

// commitTimeout giới hạn thời gian commit offset khi đang dừng (ctx đã huỷ).
const commitTimeout = 10 * time.Second

// pollOnce xử lý một lượt poll. Luôn gọi AllowRebalance trước khi trả về: client dựng với
// BlockRebalanceOnPoll, bỏ sót thì rời nhóm (Close) sẽ treo.
func (c *Consumer) pollOnce(ctx context.Context) (stop bool, err error) {
	fetches := c.client.PollFetches(ctx)
	defer c.client.AllowRebalance()
	if ctx.Err() != nil || fetches.IsClientClosed() {
		return true, nil
	}
	fetches.EachError(func(topic string, partition int32, err error) {
		c.cfg.Logger.ErrorContext(ctx, "lỗi đọc Kafka", slog.String("topic", topic),
			slog.Int("partition", int(partition)), slog.String("error", err.Error()))
	})
	var done []*kgo.Record
	var procErr error
	fetches.EachRecord(func(rec *kgo.Record) {
		if procErr != nil {
			return
		}
		if err := c.Process(ctx, rec); err != nil {
			procErr = err
			return
		}
		done = append(done, rec)
	})
	if len(done) > 0 {
		// Bản ghi đã xử lý xong vẫn commit khi đang dừng, để lần chạy sau không giao lại.
		cctx, cancel := context.WithTimeout(context.WithoutCancel(ctx), commitTimeout)
		defer cancel()
		if err := c.client.CommitRecords(cctx, done...); err != nil {
			return true, fmt.Errorf("kafka commit: %w", err)
		}
	}
	if procErr != nil {
		if ctx.Err() != nil {
			return true, nil
		}
		return true, procErr
	}
	return ctx.Err() != nil, nil
}

// Process xử lý một bản ghi. Trả nil khi bản ghi đã xong (xử lý được, trùng, hoặc đã vào dead
// letter) và được phép commit.
func (c *Consumer) Process(ctx context.Context, rec *kgo.Record) error {
	ctx = otel.GetTextMapPropagator().Extract(ctx, &headerCarrier{rec: rec})
	ctx, span := c.tracer.Start(ctx, "consume "+rec.Topic, trace.WithSpanKind(trace.SpanKindConsumer),
		trace.WithAttributes(attribute.String("messaging.system", "kafka"),
			attribute.String("messaging.destination.name", rec.Topic)))
	defer span.End()

	var env Envelope
	if err := json.Unmarshal(rec.Value, &env); err != nil {
		return c.deadLetter(ctx, rec, 0, retry.Permanent(err))
	}
	if env.RequestID != nil {
		ctx = requestid.With(ctx, *env.RequestID)
	}
	log := c.cfg.Logger.With(slog.String("event_id", env.EventID), slog.String("event_name", env.EventName))

	seen, err := c.cfg.Dedup.Seen(ctx, env.EventID)
	if err != nil {
		return fmt.Errorf("kafka dedup: %w", err)
	}
	if seen {
		log.DebugContext(ctx, "bỏ qua sự kiện đã xử lý (QT-E1)")
		return nil
	}

	var lastErr error
	attempts := 0
	for attempts <= c.cfg.MaxRetries {
		if attempts > 0 {
			if err := retry.Wait(ctx, c.cfg.Backoff, attempts); err != nil {
				return err
			}
		}
		attempts++
		lastErr = c.cfg.Handler(ctx, env)
		if lastErr == nil {
			if err := c.cfg.Dedup.MarkDone(ctx, env.EventID); err != nil {
				log.WarnContext(ctx, "không ghi được khoá khử trùng; sự kiện có thể được xử lý lại", slog.String("error", err.Error()))
			}
			return nil
		}
		if ctx.Err() != nil {
			return ctx.Err()
		}
		log.WarnContext(ctx, "xử lý sự kiện lỗi", slog.Int("attempt", attempts), slog.String("error", lastErr.Error()))
		if retry.IsPermanent(lastErr) {
			break
		}
	}
	return c.deadLetter(ctx, rec, attempts, lastErr)
}

// deadLetter chép nguyên bản ghi sang gddd.domain.dlt.<service>, thêm header lý do.
func (c *Consumer) deadLetter(ctx context.Context, rec *kgo.Record, attempts int, cause error) error {
	dlt := &kgo.Record{
		Topic: DeadLetterTopic(c.cfg.Service),
		Key:   rec.Key,
		Value: rec.Value,
		Headers: append(append([]kgo.RecordHeader(nil), rec.Headers...),
			kgo.RecordHeader{Key: HeaderDLTError, Value: []byte(gddlog.RedactString(cause.Error()))},
			kgo.RecordHeader{Key: HeaderDLTTopic, Value: []byte(rec.Topic)},
			kgo.RecordHeader{Key: HeaderDLTPartition, Value: []byte(strconv.Itoa(int(rec.Partition)))},
			kgo.RecordHeader{Key: HeaderDLTOffset, Value: []byte(strconv.FormatInt(rec.Offset, 10))},
			kgo.RecordHeader{Key: HeaderDLTAttempts, Value: []byte(strconv.Itoa(attempts))},
			kgo.RecordHeader{Key: HeaderDLTConsumer, Value: []byte(c.cfg.Service)},
			kgo.RecordHeader{Key: HeaderDLTFailedAt, Value: []byte(time.Now().UTC().Format(time.RFC3339))},
		),
	}
	if err := c.client.ProduceSync(ctx, dlt).FirstErr(); err != nil {
		return fmt.Errorf("kafka ghi dead letter %s: %w", dlt.Topic, err)
	}
	c.cfg.Logger.ErrorContext(ctx, "sự kiện chuyển vào dead letter (QT-E2)",
		slog.String("dead_letter_topic", dlt.Topic), slog.String("source_topic", rec.Topic),
		slog.Int64("offset", rec.Offset), slog.Int("attempts", attempts), slog.String("error", cause.Error()))
	return nil
}
