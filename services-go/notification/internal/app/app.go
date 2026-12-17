// Package app dựng và chạy notification-service: bốn consumer RabbitMQ (một mỗi kênh), consumer
// Kafka sự kiện hồ sơ và an toàn tài khoản, job phát hộp thư ra, job tạo phân vùng notification
// (lúc khởi động và theo GDDD_PARTITION_INTERVAL), HTTP (/healthz, /readyz, hộp thư trong ứng
// dụng, /admin/templates/**).
package app

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"net"
	"net/http"
	"time"

	amqp "github.com/rabbitmq/amqp091-go"
	"github.com/redis/go-redis/v9"
	"github.com/twmb/franz-go/pkg/kgo"
	"golang.org/x/sync/errgroup"
	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"

	"gddd-cantho/libs/go/dedup"
	"gddd-cantho/libs/go/grpcserver"
	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/otel"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/auth"
	"gddd-cantho/services-go/notification/internal/channel"
	"gddd-cantho/services-go/notification/internal/config"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/events"
	"gddd-cantho/services-go/notification/internal/httpapi"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/outbox"
	"gddd-cantho/services-go/notification/internal/store"
	"gddd-cantho/services-go/notification/internal/template"
)

// App giữ các thành phần đang chạy.
type App struct {
	cfg       config.Config
	logger    *slog.Logger
	store     *store.Store
	amqp      *amqp.Connection
	redis     *redis.Client
	kafka     *kgo.Client
	txConn    *grpc.ClientConn
	idConn    *grpc.ClientConn
	identity  *identity.Client
	relay     *outbox.Relay
	consumers []*rabbitmq.Consumer
	events    *kafka.Consumer
	http      *http.Server
	listener  net.Listener
	closers   []func()
}

// New dựng App; lỗi ở bất kỳ phụ thuộc nào thì dọn phần đã mở.
func New(ctx context.Context, cfg config.Config, logger *slog.Logger) (_ *App, err error) {
	a := &App{cfg: cfg, logger: logger}
	defer func() {
		if err != nil {
			a.Close()
		}
	}()
	if a.store, err = store.Open(ctx, cfg.PGURL); err != nil {
		return nil, err
	}
	a.closers = append(a.closers, a.store.Close)
	if err = a.ensurePartitions(ctx); err != nil {
		return nil, err
	}
	if err = a.openIdentity(); err != nil {
		return nil, err
	}
	if err = a.openRedis(ctx); err != nil {
		return nil, err
	}
	dd, err := dedup.NewRedis(a.redis, cfg.ServiceName)
	if err != nil {
		return nil, err
	}
	pub, err := a.openRabbit()
	if err != nil {
		return nil, err
	}
	if err = a.wireDispatch(dd); err != nil {
		return nil, err
	}
	if err = a.wireEvents(dd, pub); err != nil {
		return nil, err
	}
	return a, a.wireHTTP(ctx)
}

// grpcClient mở kết nối gRPC nội bộ. CẦN CHỐT: T0.5-INTERNAL-AUTH — xác thực gRPC nội bộ
// (mTLS, docs/09) chưa chốt; tạm kênh không mã hoá trong cụm.
func grpcClient(addr string) (*grpc.ClientConn, error) {
	return grpc.NewClient(addr, grpc.WithTransportCredentials(insecure.NewCredentials()),
		otel.GRPCClientOption(), grpc.WithChainUnaryInterceptor(grpcserver.RequestIDClientInterceptor()))
}

func (a *App) openIdentity() error {
	var err error
	if a.idConn, err = grpcClient(a.cfg.IdentityGRPCAddr); err != nil {
		return fmt.Errorf("kết nối identity-service: %w", err)
	}
	a.closers = append(a.closers, func() { _ = a.idConn.Close() })
	a.identity = identity.New(a.idConn)
	return nil
}

// ensurePartitions gọi notification.ensure_notification_partitions; cảnh báo khi phân vùng
// DEFAULT có dòng (docs/10 mục 10.6: phải rỗng khi vận hành bình thường).
func (a *App) ensurePartitions(ctx context.Context) error {
	n, err := a.store.EnsurePartitions(ctx, a.cfg.PartitionMonthsAhead)
	if err != nil {
		return err
	}
	a.logger.InfoContext(ctx, "đã kiểm phân vùng notification", slog.Int("created", n),
		slog.Int("months_ahead", a.cfg.PartitionMonthsAhead))
	if rows, err := a.store.DefaultPartitionRows(ctx); err == nil && rows > 0 {
		a.logger.WarnContext(ctx, "phân vùng DEFAULT của notification có dòng", slog.Int("rows", rows))
	}
	return nil
}

// runPartitions gọi ensurePartitions theo chu kỳ tới khi ctx huỷ; lỗi chỉ ghi nhật ký.
func (a *App) runPartitions(ctx context.Context) error {
	t := time.NewTicker(a.cfg.PartitionInterval)
	defer t.Stop()
	for {
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
			if err := a.ensurePartitions(ctx); err != nil && ctx.Err() == nil {
				a.logger.ErrorContext(ctx, "tạo phân vùng notification lỗi", slog.String("error", err.Error()))
			}
		}
	}
}

func (a *App) openRedis(ctx context.Context) error {
	opts, err := redis.ParseURL(a.cfg.RedisURL)
	if err != nil {
		return fmt.Errorf("đọc GDDD_REDIS_URL: %w", err)
	}
	a.redis = redis.NewClient(opts)
	a.closers = append(a.closers, func() { _ = a.redis.Close() })
	if err := a.redis.Ping(ctx).Err(); err != nil {
		return fmt.Errorf("kết nối Redis: %w", err)
	}
	return nil
}

func (a *App) openRabbit() (*rabbitmq.Publisher, error) {
	conn, err := amqp.Dial(a.cfg.RabbitURL)
	if err != nil {
		return nil, fmt.Errorf("kết nối RabbitMQ: %w", err)
	}
	a.amqp = conn
	a.closers = append(a.closers, func() { _ = conn.Close() })
	ch, err := conn.Channel()
	if err != nil {
		return nil, fmt.Errorf("mở kênh RabbitMQ: %w", err)
	}
	if err := rabbitmq.Declare(ch, rabbitmq.DefaultTopology()); err != nil {
		return nil, err
	}
	_ = ch.Close()
	pubCh, err := conn.Channel()
	if err != nil {
		return nil, fmt.Errorf("mở kênh phát RabbitMQ: %w", err)
	}
	return rabbitmq.NewPublisher(pubCh)
}

func (a *App) wireDispatch(dd dedup.Store) error {
	cfg := a.cfg
	d := &dispatch.Dispatcher{Templates: a.store, Store: a.store, Logger: a.logger, Deployment: cfg.Deployment(), Senders: map[string]channel.Sender{
		"zalo": channel.NewZalo(channel.ZaloConfig{BaseURL: cfg.Zalo.BaseURL, AccessToken: cfg.Zalo.AccessToken, Timeout: cfg.Zalo.Timeout}),
		"sms": channel.NewSMS(channel.SMSConfig{BaseURL: cfg.SMS.BaseURL, Token: cfg.SMS.Token, Brandname: cfg.SMS.Brandname,
			Timeout: cfg.SMS.Timeout}),
		"email": channel.NewEmail(channel.EmailConfig{Addr: cfg.Email.SMTPAddr, From: cfg.Email.From, Username: cfg.Email.Username,
			Password: cfg.Email.Password, RequireTLS: cfg.Email.RequireTLS, Timeout: cfg.Email.Timeout}),
	}}
	backoff, err := cfg.Backoff()
	if err != nil {
		return err
	}
	for _, ch := range template.Channels {
		amqpCh, err := a.amqp.Channel()
		if err != nil {
			return fmt.Errorf("mở kênh tiêu thụ %s: %w", ch, err)
		}
		c, err := rabbitmq.NewConsumer(amqpCh, rabbitmq.ConsumerConfig{Queue: "notification.dispatch." + ch,
			Service: cfg.ServiceName, Handler: d.Handle, Dedup: dd, Prefetch: cfg.RabbitPrefetch,
			Backoff: retry.Backoff(backoff), Logger: a.logger})
		if err != nil {
			return err
		}
		a.consumers = append(a.consumers, c)
	}
	return nil
}

func (a *App) wireEvents(dd dedup.Store, pub *rabbitmq.Publisher) error {
	var err error
	if a.txConn, err = grpcClient(a.cfg.TransactionGRPCAddr); err != nil {
		return fmt.Errorf("kết nối transaction-service: %w", err)
	}
	a.closers = append(a.closers, func() { _ = a.txConn.Close() })
	a.kafka, err = kgo.NewClient(kafka.ConsumerOptions(a.cfg.KafkaBrokers, a.cfg.ServiceName, events.Topics...)...)
	if err != nil {
		return fmt.Errorf("client Kafka: %w", err)
	}
	a.closers = append(a.closers, a.kafka.Close)
	pc, err := kgo.NewClient(kafka.ProducerOptions(a.cfg.KafkaBrokers)...)
	if err != nil {
		return fmt.Errorf("client Kafka phát: %w", err)
	}
	a.closers = append(a.closers, pc.Close)
	prod, err := kafka.NewProducer(pc)
	if err != nil {
		return err
	}
	a.relay = &outbox.Relay{Store: a.store, Publisher: prod, Interval: a.cfg.OutboxInterval, BatchSize: a.cfg.OutboxBatch,
		Logger: a.logger}
	h := &events.Handler{Cases: events.NewGRPCCases(a.txConn), Contacts: a.identity, Names: a.identity,
		Officers: a.identity, Templates: a.store, Publisher: pub, Logger: a.logger}
	a.events, err = kafka.NewConsumer(a.kafka, kafka.ConsumerConfig{Service: a.cfg.ServiceName, Handler: h.Handle,
		Dedup: dd, Logger: a.logger})
	return err
}

func (a *App) wireHTTP(ctx context.Context) error {
	cit, err := auth.NewVerifier(ctx, auth.Realm{Issuer: a.cfg.CitizenRealm.Issuer, Audience: a.cfg.CitizenRealm.Audience,
		JWKSURL: a.cfg.CitizenRealm.JWKSURL, SubjectClaim: a.cfg.CitizenSubjectClaim()})
	if err != nil {
		return err
	}
	off, err := auth.NewVerifier(ctx, auth.Realm{Issuer: a.cfg.OfficerRealm.Issuer, Audience: a.cfg.OfficerAudience(),
		JWKSURL: a.cfg.OfficerRealm.JWKSURL, SubjectClaim: a.cfg.OfficerSubjectClaim()})
	if err != nil {
		return err
	}
	h := &httpapi.Handler{Inbox: a.store, Templates: a.store, News: a.store, Citizen: cit, Officer: off, Directory: a.identity,
		Names: a.identity, Ready: a.ready, Deployment: a.cfg.Deployment(), Logger: a.logger}
	a.http = &http.Server{Handler: otel.HTTPMiddleware(a.logger, "notification-service", h.Routes()),
		ReadHeaderTimeout: 5 * time.Second}
	a.listener, err = net.Listen("tcp", a.cfg.HTTPAddr)
	if err != nil {
		return fmt.Errorf("lắng nghe HTTP: %w", err)
	}
	return nil
}

// Addr trả địa chỉ HTTP đang lắng nghe.
func (a *App) Addr() string { return a.listener.Addr().String() }

func (a *App) ready(ctx context.Context) error {
	if err := a.store.Ping(ctx); err != nil {
		return fmt.Errorf("PostgreSQL: %w", err)
	}
	if a.amqp.IsClosed() {
		return errors.New("RabbitMQ: kết nối đã đóng")
	}
	if err := a.redis.Ping(ctx).Err(); err != nil {
		return fmt.Errorf("kết nối Redis: %w", err)
	}
	return nil
}

// Run chạy tới khi ctx huỷ hoặc một thành phần lỗi (consumer mất kênh thì trả lỗi để khởi động lại).
func (a *App) Run(ctx context.Context) error {
	g, gctx := errgroup.WithContext(ctx)
	for _, c := range a.consumers {
		g.Go(func() error { return c.Run(gctx) })
	}
	g.Go(func() error { return a.events.Run(gctx) })
	g.Go(func() error { return a.relay.Run(gctx) })
	g.Go(func() error { return a.runPartitions(gctx) })
	g.Go(func() error {
		if err := a.http.Serve(a.listener); err != nil && !errors.Is(err, http.ErrServerClosed) {
			return fmt.Errorf("HTTP: %w", err)
		}
		return nil
	})
	g.Go(func() error {
		<-gctx.Done()
		sctx, cancel := context.WithTimeout(context.Background(), a.cfg.ShutdownGrace)
		defer cancel()
		return a.http.Shutdown(sctx)
	})
	a.logger.Info("notification-service sẵn sàng", slog.String("http", a.Addr()))
	return g.Wait()
}

// Close đóng các kết nối theo thứ tự ngược lúc mở.
func (a *App) Close() {
	for i := len(a.closers) - 1; i >= 0; i-- {
		a.closers[i]()
	}
	a.closers = nil
}

// SeedTemplates nạp mẫu khởi tạo (template.Seeds) thành đầu mục và bản nháp v1 do draftedBy soạn.
// Không phát hành: cán bộ khác có template.publish phát hành qua /admin/templates (QT-TP2).
func SeedTemplates(ctx context.Context, cfg config.Config, draftedBy string, logger *slog.Logger) error {
	seeds, err := template.Seeds()
	if err != nil {
		return err
	}
	st, err := store.Open(ctx, cfg.PGURL)
	if err != nil {
		return err
	}
	defer st.Close()
	for _, sd := range seeds {
		res, err := st.SeedTemplate(ctx, sd, draftedBy)
		if err != nil {
			return err
		}
		logger.InfoContext(ctx, "nạp mẫu thông báo", slog.String("code", res.Code), slog.Bool("header_added", res.HeaderAdded),
			slog.Bool("topic_replaced", res.TopicReplaced),
			slog.String("draft_id", res.DraftID), slog.String("skipped", res.SkippedCause))
	}
	return nil
}
