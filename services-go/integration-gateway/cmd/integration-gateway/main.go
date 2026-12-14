// Lệnh integration-gateway: đầu nối VNPT iLIS (docs/05 mục 5.2), đồng bộ theo lô và theo sự
// kiện, gRPC IlisService; bốn đầu nối Cổng thanh toán, Kho bạc, Thuế, công chứng với gRPC
// PaymentGatewayService, TreasuryService, TaxService, NotaryService và tác vụ tax_obligation (T3.1b);
// phát sự kiện qua hộp thư ra sang Kafka.
//
// Chạy: integration-gateway [-config tệp.env ...]
//
//	integration-gateway -healthcheck   gọi /healthz trên GDDD_HTTP_ADDR (healthcheck Docker)
package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"log/slog"
	"net"
	"net/http"
	"os"
	"os/signal"
	"strings"
	"syscall"
	"time"

	"github.com/redis/go-redis/v9"
	"github.com/twmb/franz-go/pkg/kgo"
	"golang.org/x/sync/errgroup"
	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"

	libcfg "gddd-cantho/libs/go/config"
	"gddd-cantho/libs/go/dedup"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	"gddd-cantho/libs/go/grpcserver"
	"gddd-cantho/libs/go/kafka"
	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/otel"
	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/adminapi"
	"gddd-cantho/services-go/integration-gateway/internal/anchor"
	"gddd-cantho/services-go/integration-gateway/internal/auth"
	"gddd-cantho/services-go/integration-gateway/internal/config"
	"gddd-cantho/services-go/integration-gateway/internal/grpcapi"
	"gddd-cantho/services-go/integration-gateway/internal/idempotency"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/lockconsumer"
	"gddd-cantho/services-go/integration-gateway/internal/monitor"
	"gddd-cantho/services-go/integration-gateway/internal/outbox"
	"gddd-cantho/services-go/integration-gateway/internal/partition"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/syncer"
	"gddd-cantho/services-go/integration-gateway/internal/taxjob"
	"gddd-cantho/services-go/integration-gateway/internal/verbosesweep"
	"gddd-cantho/services-go/integration-gateway/internal/webhook"
)

// version gắn lúc build (-ldflags "-X main.version=...").
var version = "dev"

type fileList []string

func (f *fileList) String() string     { return strings.Join(*f, ",") }
func (f *fileList) Set(v string) error { *f = append(*f, v); return nil }

func main() {
	var files fileList
	flag.Var(&files, "config", "tệp cấu hình KEY=VALUE (lặp được)")
	hc := flag.Bool("healthcheck", false, "gọi /healthz rồi thoát")
	flag.Parse()
	if *hc {
		os.Exit(healthcheck())
	}
	if err := run(files); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func healthcheck() int {
	addr := os.Getenv("GDDD_HTTP_ADDR")
	port := addr[strings.LastIndex(addr, ":")+1:]
	client := http.Client{Timeout: 2 * time.Second}
	resp, err := client.Get("http://127.0.0.1:" + port + "/healthz")
	if err != nil {
		return 1
	}
	defer func() { _ = resp.Body.Close() }()
	if resp.StatusCode != http.StatusOK {
		return 1
	}
	return 0
}

func run(files []string) error {
	cfg, err := config.Load(files...)
	if err != nil {
		return err
	}
	logger, err := golog.New(os.Stdout, golog.Options{Service: cfg.ServiceName, Environment: cfg.Environment, Level: cfg.LogLevel})
	if err != nil {
		return err
	}
	desc, _ := libcfg.Describe(&cfg)
	logger.Info("khởi động integration-gateway", slog.String("version", version), slog.Any("config", desc))

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	shutdownOtel, err := otel.Setup(ctx, otel.Options{ServiceName: cfg.ServiceName, ServiceVersion: version,
		Environment: cfg.Environment, Endpoint: cfg.OTLPEndpoint, Insecure: cfg.OTLPInsecure})
	if err != nil {
		return err
	}
	defer func() { _ = shutdownOtel(context.Background()) }()

	st, err := store.Open(ctx, cfg.PGURL)
	if err != nil {
		return err
	}
	defer st.Close()

	app, err := wire(ctx, cfg, st, logger)
	if err != nil {
		return err
	}
	defer app.close()
	return app.serve(ctx, cfg, logger)
}

type application struct {
	syncer   *syncer.Syncer
	grpc     *grpcserver.Server
	http     *http.Server
	relay    *outbox.Relay
	parts    *partition.Maintainer
	verbose  *verbosesweep.Sweeper
	consumer *kafka.Consumer
	kafka    *kgo.Client
	lpConn   *grpc.ClientConn
	partners *partners
	taxPoll  *taxjob.Poller
	closers  []func()
}

func (a *application) close() {
	for _, c := range a.closers {
		c()
	}
}

func wire(ctx context.Context, cfg config.Config, st *store.Store, logger *slog.Logger) (*application, error) {
	app := &application{}
	ep, err := st.Endpoint(ctx, ilis.EndpointCode)
	if err != nil {
		return nil, err
	}
	mon := monitor.New(ilis.EndpointCode, st, st, time.Duration(ep.LatencyWarningMs)*time.Millisecond,
		ep.Status, ilis.CircuitState(ep.CircuitState), logger, nil)
	breaker := ilis.NewBreaker(cfg.Ilis.CircuitFailureThreshold, cfg.Ilis.CircuitOpenDuration, nil, mon.OnCircuitChange)
	transport, _ := config.ParseDurations(cfg.Ilis.TransportBackoff)
	rateLimit, _ := config.ParseDurations(cfg.Ilis.RateLimitBackoff)
	client, err := ilis.NewClient(ilis.Options{
		BaseURL: cfg.Ilis.BaseURL, BearerToken: cfg.Ilis.BearerToken, Timeout: cfg.Ilis.HTTPTimeout,
		RatePerSec: cfg.Ilis.RateLimitPerSecond, RateBurst: cfg.Ilis.RateLimitBurst,
		Policy:  ilis.Policy{TransportBackoff: transport, RateLimitBackoff: rateLimit, JitterPercent: cfg.Ilis.JitterPercent},
		Breaker: breaker, Observer: mon,
	})
	if err != nil {
		return nil, err
	}

	// CẦN CHỐT: T0.5-INTERNAL-AUTH — xác thực gRPC nội bộ chưa chốt; tạm kênh không mã hoá
	// trong mạng cụm.
	app.lpConn, err = grpc.NewClient(cfg.LandParcelGRPCAddr,
		grpc.WithTransportCredentials(insecure.NewCredentials()), otel.GRPCClientOption(),
		grpc.WithChainUnaryInterceptor(grpcserver.RequestIDClientInterceptor()))
	if err != nil {
		return nil, fmt.Errorf("kết nối land-parcel-service: %w", err)
	}
	app.closers = append(app.closers, func() { _ = app.lpConn.Close() })
	reader := platform.NewGRPCReader(app.lpConn)

	bp, _ := config.ParsePercentBasisPoints(cfg.Ilis.AreaDiffThresholdPercent)
	app.syncer = &syncer.Syncer{Ilis: client, Platform: reader, Store: st, PageSize: cfg.Ilis.PageSize,
		AreaThresholdBP: bp, Pepper: cfg.NationalIDPepper, StaleAfter: cfg.Ilis.StaleJobAfter, Logger: logger}

	app.grpc, err = grpcserver.New(grpcserver.Options{Logger: logger, Environment: cfg.Environment})
	if err != nil {
		return nil, err
	}
	igv1.RegisterIlisServiceServer(app.grpc.GRPC(), &grpcapi.Server{Ilis: client, Catalog: reader,
		Reconcile: st, Endpoints: st, Breaker: breaker,
		Pepper: cfg.NationalIDPepper, Logger: logger,
		CallTimeout: cfg.Ilis.HTTPTimeout, DeadlineMargin: cfg.Ilis.GRPCDeadlineMargin})

	rc, err := app.redis(ctx, cfg)
	if err != nil {
		return nil, err
	}
	admin, err := app.wireAdmin(ctx, cfg, st, rc, logger)
	if err != nil {
		return nil, err
	}
	if app.partners, err = wirePartners(ctx, cfg, st, logger); err != nil {
		return nil, err
	}
	app.taxPoll = registerPartnerServices(app.grpc.GRPC(), app.partners, cfg, st, logger)
	monitors := map[string]*monitor.Monitor{ilis.EndpointCode: mon}
	for code, m := range app.partners.monitors {
		monitors[code] = m
	}
	approvers, ok := admin.Access.(access.ByIDProvider)
	if !ok {
		return nil, errors.New("AccessService không hỗ trợ tra cán bộ theo officer_id (người duyệt QT-IL3)")
	}
	integrations := &adminapi.Integrations{Handler: admin, Store: st, Approvers: approvers,
		ExportMaxRecords: cfg.ExportMaxRecords, OnLatencyWarning: func(code string, ms int) {
			if m, ok := monitors[code]; ok {
				m.SetLatencyWarning(time.Duration(ms) * time.Millisecond)
			}
		}}
	h := &webhook.Handler{Token: cfg.Ilis.WebhookToken, Receipts: st, Audit: st, Ready: st.Ping, Logger: logger,
		Extra: func(mux *http.ServeMux) {
			admin.Register(mux)
			integrations.Register(mux)
			app.partners.webhooks.Register(mux)
		}}
	app.http = &http.Server{Addr: cfg.HTTPAddr, Handler: otel.HTTPMiddleware(logger, "integration-gateway", h.Routes()),
		ReadHeaderTimeout: 5 * time.Second}

	app.kafka, err = kgo.NewClient(kafka.ProducerOptions(cfg.KafkaBrokers)...)
	if err != nil {
		return nil, fmt.Errorf("client Kafka: %w", err)
	}
	app.closers = append(app.closers, app.kafka.Close)
	producer, err := kafka.NewProducer(app.kafka)
	if err != nil {
		return nil, err
	}
	app.relay = &outbox.Relay{Store: st, Publisher: producer, Interval: cfg.OutboxPollInterval,
		BatchSize: cfg.OutboxBatchSize, Logger: logger}
	// Phân vùng tháng integration_call_log: khi khởi động và mỗi ngày (docs/10 mục 10.6).
	app.parts = &partition.Maintainer{Store: st, MonthsAhead: partition.DefaultMonthsAhead,
		Interval: partition.DefaultInterval, Logger: logger}
	// Tự tắt cửa sổ ghi tạm hết hạn kèm kiểm toán và cảnh báo (QT-IL2, QT-IL3; task T3.8).
	app.verbose = &verbosesweep.Sweeper{Store: st, Interval: verbosesweep.DefaultInterval, Logger: logger}
	if err := app.wireLockConsumer(cfg, st, rc, logger); err != nil {
		return nil, err
	}
	return app, nil
}

// redis mở client Redis dùng chung cho khử trùng sự kiện và khoá Idempotency-Key.
func (a *application) redis(ctx context.Context, cfg config.Config) (*redis.Client, error) {
	opts, err := redis.ParseURL(cfg.RedisURL)
	if err != nil {
		return nil, fmt.Errorf("đọc GDDD_REDIS_URL: %w", err)
	}
	rc := redis.NewClient(opts)
	a.closers = append(a.closers, func() { _ = rc.Close() })
	if err := rc.Ping(ctx).Err(); err != nil {
		return nil, fmt.Errorf("kết nối Redis: %w", err)
	}
	return rc, nil
}

// wireAdmin dựng tuyến quản trị /api/v1/admin/sync-errors, /api/v1/admin/sync-jobs (task T2.10):
// token realm cán bộ kiểm theo JWKS, ngữ cảnh phân quyền đọc từ identity-service ở mỗi yêu cầu.
func (a *application) wireAdmin(ctx context.Context, cfg config.Config, st *store.Store, rc *redis.Client,
	logger *slog.Logger) (*adminapi.Handler, error) {
	verifier, err := auth.NewVerifier(ctx, auth.Realm{Issuer: cfg.OfficerRealm.Issuer, Audience: cfg.OfficerRealm.Audience,
		JWKSURL: cfg.OfficerRealm.JWKSURL})
	if err != nil {
		return nil, err
	}
	// CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực gRPC nội bộ; tạm kênh không mã hoá trong cụm.
	conn, err := grpc.NewClient(cfg.IdentityGRPCAddr,
		grpc.WithTransportCredentials(insecure.NewCredentials()), otel.GRPCClientOption(),
		grpc.WithChainUnaryInterceptor(grpcserver.RequestIDClientInterceptor()))
	if err != nil {
		return nil, fmt.Errorf("kết nối identity-service: %w", err)
	}
	a.closers = append(a.closers, func() { _ = conn.Close() })
	// SyncError.anchor đọc qua AnchorService.BatchGetRecordAnchorStatus (chỉ đọc, task T2.10c).
	// CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — như trên.
	bcConn, err := grpc.NewClient(cfg.BlockchainGRPCAddr,
		grpc.WithTransportCredentials(insecure.NewCredentials()), otel.GRPCClientOption(),
		grpc.WithChainUnaryInterceptor(grpcserver.RequestIDClientInterceptor()))
	if err != nil {
		return nil, fmt.Errorf("kết nối blockchain-service: %w", err)
	}
	a.closers = append(a.closers, func() { _ = bcConn.Close() })
	return &adminapi.Handler{Verifier: verifier, Access: access.NewGRPCProvider(conn), Store: st,
		Idempotency: idempotency.NewRedis(rc, cfg.ServiceName), Anchors: anchor.NewGRPCReader(bcConn),
		AnchorTimeout: cfg.AnchorReadTimeout, Logger: logger}, nil
}

// wireLockConsumer dựng bộ tiêu thụ parcel.locked: nhóm tiêu thụ là tên service, khử trùng theo
// event_id trên Redis (libs/go/dedup), dead letter gddd.domain.dlt.<service>.
func (a *application) wireLockConsumer(cfg config.Config, st *store.Store, rc *redis.Client, logger *slog.Logger) error {
	dd, err := dedup.NewRedis(rc, cfg.ServiceName)
	if err != nil {
		return err
	}
	cl, err := kgo.NewClient(kafka.ConsumerOptions(cfg.KafkaBrokers, cfg.ServiceName, lockconsumer.Topic)...)
	if err != nil {
		return fmt.Errorf("client Kafka tiêu thụ: %w", err)
	}
	a.closers = append(a.closers, cl.Close)
	h := &lockconsumer.Handler{Store: st, Logger: logger}
	a.consumer, err = kafka.NewConsumer(cl, kafka.ConsumerConfig{Service: cfg.ServiceName, Handler: h.Handle,
		Dedup: dd, Logger: logger})
	return err
}

func (a *application) serve(ctx context.Context, cfg config.Config, logger *slog.Logger) error {
	sched, err := syncer.Schedule(ctx, a.syncer, cfg.Ilis.FullSyncCron, cfg.Ilis.DeltaSyncCron)
	if err != nil {
		return err
	}
	sched.Start()
	defer sched.Stop()

	lis, err := net.Listen("tcp", cfg.GRPCAddr)
	if err != nil {
		return fmt.Errorf("lắng nghe gRPC: %w", err)
	}
	g, gctx := errgroup.WithContext(ctx)
	g.Go(func() error { return a.grpc.Serve(gctx, lis, cfg.ShutdownGrace) })
	g.Go(func() error {
		if err := a.http.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
			return fmt.Errorf("HTTP: %w", err)
		}
		return nil
	})
	g.Go(func() error {
		<-gctx.Done()
		sctx, cancel := context.WithTimeout(context.Background(), cfg.ShutdownGrace)
		defer cancel()
		return a.http.Shutdown(sctx)
	})
	g.Go(func() error { return a.relay.Run(gctx) })
	g.Go(func() error { return a.parts.Run(gctx) })
	g.Go(func() error { return a.verbose.Run(gctx) })
	g.Go(func() error { return a.consumer.Run(gctx) })
	g.Go(func() error { return a.taxPoll.Run(gctx, cfg.TaxPoll.Tick) })
	g.Go(func() error { a.syncer.Work(gctx, cfg.Ilis.WorkerPollInterval); return nil })
	logger.Info("integration-gateway sẵn sàng", slog.String("grpc", cfg.GRPCAddr), slog.String("http", cfg.HTTPAddr))
	return g.Wait()
}
