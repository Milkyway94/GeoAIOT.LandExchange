// Lệnh blockchain-service: sổ cái ba lớp sau một interface Adapter/Strategy (lớp 1 chuỗi băm nội
// bộ và Besu qua hợp đồng AnchorRegistry hiện thực; NDAChain chưa hiện thực), ghi audit_log từ audit.entry_recorded, gom Merkle,
// dấu thời gian TSA RFC 3161 (mắt chuỗi và gốc Merkle của lô), gRPC AnchorService, tra cứu mã xác
// minh công khai, tuyến quản trị /api/v1/admin/** (nhật ký kiểm toán, lô ghi mốc, trạng thái lớp sổ
// cái, cảnh báo bảo mật), lưu cảnh báo security.alert_raised, giữ phân vùng tháng của audit_log.
//
// Chạy: blockchain-service [-config tệp.env ...]
//
//	blockchain-service -healthcheck   gọi /healthz trên GDDD_HTTP_ADDR (healthcheck Docker)
package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"log/slog"
	"math/big"
	"net"
	"net/http"
	"os"
	"os/signal"
	"strings"
	"syscall"
	"time"

	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/ethclient"
	"github.com/ethereum/go-ethereum/rpc"
	"github.com/twmb/franz-go/pkg/kgo"
	"golang.org/x/sync/errgroup"
	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"

	libcfg "gddd-cantho/libs/go/config"
	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
	"gddd-cantho/libs/go/grpcserver"
	"gddd-cantho/libs/go/kafka"
	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/otel"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/adminapi"
	"gddd-cantho/services-go/blockchain/internal/anchoring"
	"gddd-cantho/services-go/blockchain/internal/auth"
	"gddd-cantho/services-go/blockchain/internal/backoff"
	"gddd-cantho/services-go/blockchain/internal/config"
	"gddd-cantho/services-go/blockchain/internal/contractmon"
	"gddd-cantho/services-go/blockchain/internal/grpcapi"
	"gddd-cantho/services-go/blockchain/internal/httpapi"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/integrity"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/ledgerpublic"
	"gddd-cantho/services-go/blockchain/internal/ledgerstatus"
	"gddd-cantho/services-go/blockchain/internal/outbox"
	"gddd-cantho/services-go/blockchain/internal/partition"
	"gddd-cantho/services-go/blockchain/internal/settings"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

// version gắn lúc build.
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
	logger.Info("khởi động blockchain-service", slog.String("version", version), slog.Any("config", desc))

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	shutdownOtel, err := otel.Setup(ctx, otel.Options{ServiceName: cfg.ServiceName, ServiceVersion: version,
		Environment: cfg.Environment, Endpoint: cfg.OTLPEndpoint, Insecure: cfg.OTLPInsecure})
	if err != nil {
		return err
	}
	defer func() { _ = shutdownOtel(context.Background()) }()

	st, err := store.Open(ctx, cfg.PGURL, cfg.PGReadURL)
	if err != nil {
		return err
	}
	defer st.Close()
	app, err := wire(cfg, st, logger)
	if err != nil {
		return err
	}
	defer app.close()
	if err := app.startupChecks(ctx, cfg, logger); err != nil {
		return err
	}
	return app.serve(ctx, cfg, logger)
}

// App là toàn bộ thành phần đã nối.
type App struct {
	GRPC     *grpcserver.Server
	HTTP     *http.Server
	Relay    *outbox.Relay
	Consumer *kafka.Consumer
	Worker   *anchoring.Worker
	Verifier *integrity.Verifier
	Scanner  *verify.Scanner
	Parts    *partition.Maintainer
	// Guard kiểm hợp đồng Besu đang cấu hình (task T5.5); nil khi Besu chưa cấu hình.
	Guard *contractmon.Guard
	// Monitor theo dõi sự kiện quản trị và đối chiếu ngược hợp đồng Besu; nil khi Besu chưa cấu hình.
	Monitor *contractmon.Monitor
	// Settings đọc system_setting qua transaction-service; nil khi chưa cấu hình địa chỉ.
	Settings settings.Source
	closers  []func()
}

func (a *App) close() {
	for _, c := range a.closers {
		c()
	}
}

func parseCIDRs(list []string) ([]*net.IPNet, error) {
	var out []*net.IPNet
	for _, s := range list {
		_, n, err := net.ParseCIDR(s)
		if err != nil {
			return nil, fmt.Errorf("GDDD_TRUSTED_PROXY_CIDRS: %w", err)
		}
		out = append(out, n)
	}
	return out, nil
}

func wire(cfg config.Config, st *store.Store, logger *slog.Logger) (*App, error) {
	layers, _ := cfg.Layers()
	immediate, _ := cfg.ImmediateTypes()
	for _, l := range layers {
		if l.Network == ledger.NetworkNDAChain {
			logger.Warn("lớp sổ cái chưa hiện thực đang được ghi: lô trên lớp này nằm chờ, không có mã xác nhận",
				slog.String("network", string(l.Network)), slog.String("role", string(l.Role)))
		}
	}
	besu, closeBesu, err := wireBesu(cfg.Besu, logger)
	if err != nil {
		return nil, err
	}
	registry, err := ledger.NewRegistry(ledger.LocalHashStore{Chain: st}, besu, ledger.NDAChainAdapter{})
	if err != nil {
		closeBesu()
		return nil, err
	}
	trust, err := tsa.LoadTrustPool(cfg.TSATrustRootsFile)
	if err != nil {
		return nil, err
	}
	tsaClient := &tsa.Client{URL: cfg.TSAURL, HTTP: &http.Client{Timeout: cfg.TSATimeout}, Trust: trust}
	// Dấu riêng của mắt chuỗi không bao giờ chặn việc ghi (task T2.C11, G8); một LinkStamper dùng chung
	// cho đường sự kiện và gRPC để cùng nhớ TSA đang ngừng.
	linkStamper := &tsa.LinkStamper{TSA: tsaClient, Cooldown: cfg.TSALinkCooldown}
	anchorSteps, _ := config.ParseDurations(cfg.AnchorRetryBackoff)
	ingestSteps, _ := config.ParseDurations(cfg.IngestRetryBackoff)
	proxies, err := parseCIDRs(cfg.TrustedProxyCIDRs)
	if err != nil {
		return nil, err
	}

	app := &App{closers: []func(){closeBesu}}
	if err := app.wireSettings(cfg); err != nil {
		return nil, err
	}
	verifySvc := &verify.Service{Resolver: verify.TableResolver{Codes: st}, Store: st, Registry: registry}
	app.GRPC, err = grpcserver.New(grpcserver.Options{Logger: logger, Environment: cfg.Environment})
	if err != nil {
		return nil, err
	}
	// Cùng nguồn với REST GET /admin/ledger/status (QT-AL8).
	statusReporter := &ledgerstatus.Reporter{Stats: st, Registry: registry, Layers: layers, Logger: logger}
	bcv1.RegisterAnchorServiceServer(app.GRPC.GRPC(), &grpcapi.Server{Store: st, TSA: linkStamper, Verify: verifySvc,
		LedgerStatus: statusReporter, Layers: layers, Immediate: immediate, Pepper: []byte(cfg.DecidedByPepper), Logger: logger})

	app.Scanner = &verify.Scanner{Step: cfg.VerifyScanDelayStep, Max: cfg.VerifyScanDelayMax}
	vh := &verify.Handler{Service: verifySvc, Scanner: app.Scanner, Alerts: st, Floor: cfg.VerifyResponseFloor,
		IPPepper: []byte(cfg.VerifyIPPepper), IPHashKey: []byte(cfg.IPHashKey), TrustedProxies: proxies, Logger: logger}
	admin, err := app.wireAdmin(cfg, st, registry, layers, logger)
	if err != nil {
		return nil, err
	}
	admin.TrustedProxies = proxies
	pl := &ledgerpublic.Handler{Store: st, Logger: logger}
	app.HTTP = &http.Server{Addr: cfg.HTTPAddr, ReadHeaderTimeout: 5 * time.Second,
		Handler: otel.HTTPMiddleware(logger, "blockchain-service", httpapi.Routes(st.Ping, verify.Path, vh, admin.Register, pl.Register))}
	app.Parts = &partition.Maintainer{Store: st, Logger: logger}

	producerClient, err := kgo.NewClient(kafka.ProducerOptions(cfg.KafkaBrokers)...)
	if err != nil {
		return nil, fmt.Errorf("client Kafka: %w", err)
	}
	app.closers = append(app.closers, producerClient.Close)
	producer, err := kafka.NewProducer(producerClient)
	if err != nil {
		return nil, err
	}
	app.Relay = &outbox.Relay{Store: st, Publisher: producer, Interval: cfg.OutboxPollInterval,
		BatchSize: cfg.OutboxBatchSize, Logger: logger}

	consumerClient, err := kgo.NewClient(kafka.ConsumerOptions(cfg.KafkaBrokers, cfg.ServiceName, ingest.Topic, ingest.AlertTopic)...)
	if err != nil {
		return nil, fmt.Errorf("client Kafka tiêu thụ: %w", err)
	}
	app.closers = append(app.closers, consumerClient.Close)
	h := &ingest.Handler{Store: st, TSA: linkStamper, Layers: layers, Immediate: immediate,
		Pepper: []byte(cfg.DecidedByPepper), Backoff: backoff.Schedule(ingestSteps, cfg.AnchorRetryJitterPercent), Logger: logger}
	// security.alert_raised (T2.C3): blockchain-service là bên tiêu thụ thứ hai, ghi cảnh báo vào audit_log.
	alerts := &ingest.AlertHandler{Store: st, Backoff: backoff.Schedule(ingestSteps, cfg.AnchorRetryJitterPercent), Logger: logger}
	app.Consumer, err = kafka.NewConsumer(consumerClient, kafka.ConsumerConfig{Service: cfg.ServiceName,
		Handler: ingest.Route(map[string]kafka.Handler{ingest.EventName: h.Handle, ingest.AlertEventName: alerts.Handle}),
		Dedup:   ingest.Dedup{Store: st}, Logger: logger})
	if err != nil {
		return nil, err
	}

	app.Worker = &anchoring.Worker{Store: st, Registry: registry, TSA: tsaClient, Layers: layers, BatchInterval: cfg.BatchInterval(),
		MaxRecords: cfg.AnchorBatchMaxRecords, PollInterval: cfg.AnchorPollInterval,
		Backoff: backoff.Schedule(anchorSteps, cfg.AnchorRetryJitterPercent), Logger: logger,
		Exclusive: map[ledger.Network]anchoring.Locker{}, Ready: map[ledger.Network]func(context.Context) error{}}
	// Một bản sao chạy vòng gửi của mỗi lớp chuỗi khối (khoá tư vấn PostgreSQL, task T5.5); lớp 1 không khoá.
	for _, l := range layers {
		if key, ok := store.SendLockKey(l.Network); ok {
			lock := st.SessionLock(key)
			app.Worker.Exclusive[l.Network] = lock
			app.closers = append(app.closers, func() { lock.Release(context.Background()) })
		}
	}
	app.wireContractMonitor(cfg.Besu, st, besu, logger)
	app.Verifier = &integrity.Verifier{Store: st, TSATrust: trust, Interval: cfg.ChainVerifyInterval, Logger: logger}
	return app, nil
}

// wireBesu dựng đầu nối lớp Besu (task T5.3). Chưa cấu hình thì trả đầu nối rỗng (lô nằm chờ,
// trạng thái not_connected); config.Validate đã bắt buộc đủ khoá khi Besu là lớp ghi. Không gọi mạng ở
// đây: Besu không khả dụng lúc khởi động không chặn service.
func wireBesu(c config.Besu, logger *slog.Logger) (*ledger.BesuAdapter, func(), error) {
	if !c.Configured() {
		return &ledger.BesuAdapter{}, func() {}, nil
	}
	if ledger.KeyFileTooOpen(c.SignerKeyFile) {
		logger.Warn("tệp khoá ký Besu đọc được bởi nhóm hoặc người khác; nên đặt quyền 600",
			slog.String("file", c.SignerKeyFile))
	}
	key, err := ledger.LoadSignerKey(c.SignerKeyFile)
	if err != nil {
		return nil, nil, err
	}
	retry, err := config.ParseDurations(c.RPCRetryBackoff)
	if err != nil {
		return nil, nil, fmt.Errorf("GDDD_BESU_RPC_RETRY_BACKOFF: %w", err)
	}
	client, err := ethclient.Dial(c.RPCURL)
	if err != nil {
		return nil, nil, fmt.Errorf("RPC Besu: %w", err)
	}
	a, err := ledger.NewBesuAdapter(ledger.BesuConfig{ChainID: new(big.Int).SetUint64(c.ChainID),
		Contract: common.HexToAddress(c.ContractAddress), Confirmations: c.Confirmations, ReceiptTimeout: c.ReceiptTimeout,
		CallTimeout: c.CallTimeout, RPCRetry: retry, GasLimit: c.GasLimit, BlockPeriod: c.BlockPeriod}, client, key, logger)
	if err != nil {
		client.Close()
		return nil, nil, err
	}
	closeAll := client.Close
	if c.OpsRPCURL != "" {
		// RPC vận hành của boot node (besu_validators_online, CẦN CHỐT: CC-216); chỉ đọc.
		ops, err := rpc.Dial(c.OpsRPCURL)
		if err != nil {
			client.Close()
			return nil, nil, fmt.Errorf("RPC vận hành Besu: %w", err)
		}
		a.WithOperatorRPC(ops)
		closeAll = func() { ops.Close(); client.Close() }
	}
	logger.Info("đầu nối sổ cái Besu", slog.String("rpc", c.RPCURL), slog.Uint64("chain_id", c.ChainID),
		slog.String("contract", c.ContractAddress), slog.String("signer", a.Signer().Hex()),
		slog.Bool("ops_rpc", c.OpsRPCURL != ""))
	return a, closeAll, nil
}

// wireSettings nối SettingService của transaction-service (tuỳ chọn, CẦN CHỐT: EV-07).
func (a *App) wireSettings(cfg config.Config) error {
	if cfg.TransactionGRPCAddr == "" {
		return nil
	}
	// CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực gRPC nội bộ; tạm kênh không mã hoá trong cụm.
	conn, err := grpc.NewClient(cfg.TransactionGRPCAddr,
		grpc.WithTransportCredentials(insecure.NewCredentials()), otel.GRPCClientOption(),
		grpc.WithChainUnaryInterceptor(grpcserver.RequestIDClientInterceptor()))
	if err != nil {
		return fmt.Errorf("kết nối transaction-service: %w", err)
	}
	a.closers = append(a.closers, func() { _ = conn.Close() })
	a.Settings = settings.GRPCSource{Client: txv1.NewSettingServiceClient(conn)}
	return nil
}

// wireContractMonitor dựng kiểm hợp đồng, theo dõi sự kiện quản trị và đối chiếu ngược khi Besu đã cấu
// hình (task T5.5), kể cả khi Besu chưa là lớp ghi.
func (a *App) wireContractMonitor(c config.Besu, st *store.Store, besu *ledger.BesuAdapter, logger *slog.Logger) {
	if !besu.Configured() {
		return
	}
	a.Guard = &contractmon.Guard{Store: st, Chain: besu, Logger: logger}
	a.Worker.Ready[ledger.NetworkBesu] = a.Guard.Ready
	lock := st.SessionLock(store.MonitorLockBesu)
	a.closers = append(a.closers, func() { lock.Release(context.Background()) })
	a.Monitor = &contractmon.Monitor{
		Watcher:    &contractmon.AdminWatcher{Store: st, Chain: besu, DeployBlock: c.ContractDeployBlock, Logger: logger},
		Reconciler: &contractmon.Reconciler{Store: st, Chain: besu, Alerts: st, Logger: logger}, Lock: lock,
		WatchInterval: c.MonitorInterval, ReconcileInterval: c.ReconcileInterval, Logger: logger}
}

// startupCheckTimeout giới hạn thời gian các kiểm lúc khởi động gọi ra ngoài.
const startupCheckTimeout = 30 * time.Second

// startupChecks: (1) hai khoá chọn lớp trong system_setting khớp biến môi trường (lệch thì từ chối khởi
// động; không đọc được thì cảnh báo); (2) hợp đồng Besu đang cấu hình chứa các lô Besu đã ghi (không thì
// từ chối khởi động; RPC Besu không khả dụng thì cảnh báo, vòng gửi Besu kiểm lại trước khi gửi).
func (a *App) startupChecks(ctx context.Context, cfg config.Config, logger *slog.Logger) error {
	cctx, cancel := context.WithTimeout(ctx, startupCheckTimeout)
	defer cancel()
	if err := settings.CheckLedgerKeys(cctx, a.Settings, cfg.LedgerPrimaryNetwork, cfg.LedgerSecondaryNetwork, logger); err != nil {
		return err
	}
	if a.Guard == nil {
		return nil
	}
	err := a.Guard.Check(cctx)
	switch {
	case err == nil:
		a.Guard.MarkChecked()
	case errors.Is(err, contractmon.ErrContractMismatch):
		return err
	default:
		logger.Warn("chưa kiểm được hợp đồng ghi mốc Besu lúc khởi động; vòng gửi Besu kiểm lại trước khi gửi",
			slog.String("error", err.Error()))
	}
	return nil
}

// wireAdmin dựng tuyến /api/v1/admin/** (task T2.3b): token realm cán bộ kiểm theo JWKS, ngữ cảnh phân
// quyền và trạng thái phiên đọc từ identity-service theo sub, sid ở mỗi yêu cầu.
func (a *App) wireAdmin(cfg config.Config, st *store.Store, registry *ledger.Registry, layers []ledger.Layer,
	logger *slog.Logger) (*adminapi.Handler, error) {
	verifier, err := auth.NewVerifier(context.Background(), auth.Realm{Issuer: cfg.OfficerRealm.Issuer,
		Audience: cfg.OfficerRealm.Audience, JWKSURL: cfg.OfficerRealm.JWKSURL})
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
	return &adminapi.Handler{Verifier: verifier, Access: access.NewGRPCProvider(conn), Store: st, Registry: registry,
		Layers: layers, Logger: logger}, nil
}

func (a *App) serve(ctx context.Context, cfg config.Config, logger *slog.Logger) error {
	lis, err := net.Listen("tcp", cfg.GRPCAddr)
	if err != nil {
		return fmt.Errorf("lắng nghe gRPC: %w", err)
	}
	g, gctx := errgroup.WithContext(ctx)
	g.Go(func() error { return a.GRPC.Serve(gctx, lis, cfg.ShutdownGrace) })
	g.Go(func() error {
		if err := a.HTTP.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
			return fmt.Errorf("HTTP: %w", err)
		}
		return nil
	})
	g.Go(func() error {
		<-gctx.Done()
		sctx, cancel := context.WithTimeout(context.Background(), cfg.ShutdownGrace)
		defer cancel()
		return a.HTTP.Shutdown(sctx)
	})
	g.Go(func() error { return a.Relay.Run(gctx) })
	g.Go(func() error { return a.Consumer.Run(gctx) })
	g.Go(func() error { return a.Worker.Run(gctx) })
	g.Go(func() error { return a.Verifier.Run(gctx) })
	g.Go(func() error { return a.Parts.Run(gctx) })
	if a.Monitor != nil {
		g.Go(func() error { return a.Monitor.Run(gctx) })
	}
	g.Go(func() error {
		t := time.NewTicker(time.Minute)
		defer t.Stop()
		for {
			select {
			case <-gctx.Done():
				return nil
			case now := <-t.C:
				a.Scanner.Prune(now)
			}
		}
	})
	logger.Info("blockchain-service sẵn sàng", slog.String("grpc", cfg.GRPCAddr), slog.String("http", cfg.HTTPAddr))
	return g.Wait()
}
