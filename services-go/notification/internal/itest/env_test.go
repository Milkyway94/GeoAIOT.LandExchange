//go:build integration

// Package itest chạy notification-service đầy đủ trong tiến trình với hạ tầng thật:
// PostgreSQL 16 + PostGIS nạp bằng db/nap-thu.sh (kết nối bằng svc_notification), RabbitMQ 4.1,
// Redis 7, Kafka (confluent-local), mailpit (SMTP), giả lập Zalo và SMS dựng từ mã nguồn
// infra/mocks/zalo, infra/mocks/sms, một CaseAccessService giả và một JWKS giả trong tiến trình.
// Không map cổng cố định; mọi container dọn sau test.
package itest

import (
	"bytes"
	"context"
	"crypto/rand"
	"crypto/rsa"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"math/big"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"os/exec"
	"path/filepath"
	"sync"
	"testing"
	"time"

	"github.com/golang-jwt/jwt/v5"
	"github.com/jackc/pgx/v5/pgxpool"
	amqp "github.com/rabbitmq/amqp091-go"
	"github.com/testcontainers/testcontainers-go"
	tckafka "github.com/testcontainers/testcontainers-go/modules/kafka"
	tcrabbit "github.com/testcontainers/testcontainers-go/modules/rabbitmq"
	"github.com/testcontainers/testcontainers-go/wait"
	"github.com/twmb/franz-go/pkg/kgo"
	"google.golang.org/grpc"

	libcfg "gddd-cantho/libs/go/config"
	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
	"gddd-cantho/libs/go/kafka"
	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/services-go/notification/internal/app"
	"gddd-cantho/services-go/notification/internal/config"
)

const (
	pgImage      = "postgis/postgis:16-3.4"
	rabbitImage  = "rabbitmq:4.1-management-alpine"
	redisImage   = "redis:7-alpine"
	kafkaImage   = "confluentinc/confluent-local:7.7.1"
	mailpitImage = "axllent/mailpit:v1.27"
	svcPassword  = "mat-khau-tam-kiem-thu"
	zaloToken    = "ma-zalo-kiem-thu"
	smsToken     = "ma-sms-kiem-thu"
	brandname    = "STNMT-CANTHO"
	issuer       = "http://keycloak-gia-lap/realms/cong-dan"
)

var (
	repoRoot   string
	adminPool  *pgxpool.Pool
	amqpConn   *amqp.Connection
	brokers    []string
	zaloURL    string
	smsURL     string
	mailpitAPI string
	apiURL     string
	signKey    *rsa.PrivateKey
	logs       = &syncBuffer{}
	cases      = &fakeCases{}
)

// syncBuffer gom nhật ký của service để kiểm không lộ dữ liệu cá nhân.
type syncBuffer struct {
	mu  sync.Mutex
	buf bytes.Buffer
}

func (b *syncBuffer) Write(p []byte) (int, error) {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.buf.Write(p)
}

func (b *syncBuffer) String() string {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.buf.String()
}

func TestMain(m *testing.M) {
	code, err := setup(m)
	if err != nil {
		fmt.Fprintln(os.Stderr, "dựng môi trường kiểm thử tích hợp:", err)
		os.Exit(1)
	}
	os.Exit(code)
}

type cleanup struct{ fns []func() }

func (c *cleanup) add(f func()) { c.fns = append(c.fns, f) }
func (c *cleanup) run() {
	for i := len(c.fns) - 1; i >= 0; i-- {
		c.fns[i]()
	}
}

func hostPort(ctx context.Context, c testcontainers.Container, port string) (string, error) {
	h, err := c.Host(ctx)
	if err != nil {
		return "", err
	}
	p, err := c.MappedPort(ctx, port)
	if err != nil {
		return "", err
	}
	return net.JoinHostPort(h, p.Port()), nil
}

func setup(m *testing.M) (int, error) {
	ctx := context.Background()
	var cl cleanup
	defer cl.run()
	var err error
	if repoRoot, err = filepath.Abs(filepath.Join("..", "..", "..", "..")); err != nil {
		return 0, err
	}
	pgURL, err := startPostgres(ctx, &cl)
	if err != nil {
		return 0, err
	}
	rc, err := tcrabbit.Run(ctx, rabbitImage)
	if rc != nil {
		cl.add(func() { _ = testcontainers.TerminateContainer(rc) })
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động RabbitMQ: %w", err)
	}
	rabbitURL, err := rc.AmqpURL(ctx)
	if err != nil {
		return 0, err
	}
	if amqpConn, err = amqp.Dial(rabbitURL); err != nil {
		return 0, err
	}
	cl.add(func() { _ = amqpConn.Close() })

	redisAddr, err := startGeneric(ctx, &cl, redisImage, "6379/tcp", nil)
	if err != nil {
		return 0, fmt.Errorf("khởi động Redis: %w", err)
	}
	kc, err := tckafka.Run(ctx, kafkaImage, tckafka.WithClusterID("itest-notification"))
	if kc != nil {
		cl.add(func() { _ = testcontainers.TerminateContainer(kc) })
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động Kafka: %w", err)
	}
	if brokers, err = kc.Brokers(ctx); err != nil {
		return 0, err
	}
	if err := createTopic(ctx); err != nil {
		return 0, err
	}
	mp, err := testcontainers.Run(ctx, mailpitImage, testcontainers.WithExposedPorts("1025/tcp", "8025/tcp"),
		testcontainers.WithWaitStrategyAndDeadline(time.Minute, wait.ForListeningPort("1025/tcp"), wait.ForListeningPort("8025/tcp")))
	if mp != nil {
		cl.add(func() { _ = testcontainers.TerminateContainer(mp) })
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động mailpit: %w", err)
	}
	smtpAddr, err := hostPort(ctx, mp, "1025/tcp")
	if err != nil {
		return 0, err
	}
	httpAddr, err := hostPort(ctx, mp, "8025/tcp")
	if err != nil {
		return 0, err
	}
	mailpitAPI = "http://" + httpAddr

	if zaloURL, err = startMock(ctx, &cl, "zalo", map[string]string{"ZALO_MOCK_ACCESS_TOKEN": zaloToken}); err != nil {
		return 0, err
	}
	if smsURL, err = startMock(ctx, &cl, "sms", map[string]string{"SMS_MOCK_TOKEN": smsToken, "SMS_MOCK_BRANDNAME": brandname}); err != nil {
		return 0, err
	}
	txAddr, err := startCases(&cl)
	if err != nil {
		return 0, err
	}
	jwksURL, err := startJWKS(&cl)
	if err != nil {
		return 0, err
	}

	cfg, err := loadConfig(map[string]string{
		"GDDD_SERVICE_NAME": "notification-service", "GDDD_ENV": "dev", "GDDD_LOG_LEVEL": "debug",
		"GDDD_HTTP_ADDR": "127.0.0.1:0", "GDDD_PG_URL": pgURL, "GDDD_RABBITMQ_URL": rabbitURL,
		"GDDD_REDIS_URL": "redis://" + redisAddr + "/0", "GDDD_KAFKA_BROKERS": brokers[0],
		"GDDD_TRANSACTION_GRPC_ADDR": txAddr,
		"GDDD_ZALO_BASE_URL":         zaloURL, "GDDD_ZALO_ACCESS_TOKEN": zaloToken, "GDDD_ZALO_TIMEOUT": "3s",
		"GDDD_SMS_BASE_URL": smsURL, "GDDD_SMS_TOKEN": smsToken, "GDDD_SMS_BRANDNAME": brandname, "GDDD_SMS_TIMEOUT": "3s",
		"GDDD_EMAIL_SMTP_ADDR": smtpAddr, "GDDD_EMAIL_FROM": "khong-tra-loi@sangiaodichdatdai.cantho.gov.vn",
		"GDDD_EMAIL_REQUIRE_TLS": "false", "GDDD_EMAIL_TIMEOUT": "5s",
		"GDDD_AUTH_CITIZEN_ISSUER": issuer, "GDDD_AUTH_CITIZEN_JWKS_URL": jwksURL, "GDDD_AUTH_CITIZEN_ID_CLAIM": "citizen_id",
		"GDDD_AUTH_OFFICER_ISSUER": issuer + "-can-bo", "GDDD_AUTH_OFFICER_JWKS_URL": jwksURL, "GDDD_AUTH_OFFICER_ID_CLAIM": "officer_id",
	})
	if err != nil {
		return 0, err
	}
	logger, err := golog.New(io.MultiWriter(logs), golog.Options{Service: "notification-service", Environment: "dev", Level: "debug"})
	if err != nil {
		return 0, err
	}
	runCtx, stop := context.WithCancel(ctx)
	a, err := app.New(runCtx, cfg, logger)
	if err != nil {
		stop()
		return 0, fmt.Errorf("dựng service: %w", err)
	}
	apiURL = "http://" + a.Addr()
	done := make(chan error, 1)
	go func() { done <- a.Run(runCtx) }()
	cl.add(func() {
		stop()
		if err := <-done; err != nil {
			fmt.Fprintln(os.Stderr, "service dừng với lỗi:", err)
		}
		a.Close()
	})
	return m.Run(), nil
}

// createTopic tạo gddd.domain.case trước khi service đăng ký nhóm tiêu thụ, bằng một sự kiện
// service bỏ qua (case.created).
func createTopic(ctx context.Context) error {
	cl, err := kgo.NewClient(append(kafka.ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		return err
	}
	defer cl.Close()
	prod, err := kafka.NewProducer(cl)
	if err != nil {
		return err
	}
	id := "0193b8a4-7c1e-7d2a-9f3b-0000000000ff"
	return prod.Publish(ctx, id, kafka.Envelope{EventID: kafka.NewEventID(), EventName: "case.created", EventVersion: 1,
		OccurredAt: time.Now().UTC(), AggregateType: "transaction_case", AggregateID: id,
		Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"}, Payload: json.RawMessage(`{"case_id":"` + id + `"}`)})
}

func loadConfig(env map[string]string) (config.Config, error) {
	var c config.Config
	err := libcfg.Load(&c, libcfg.Options{LookupEnv: func(k string) (string, bool) { v, ok := env[k]; return v, ok }})
	return c, err
}

func startGeneric(ctx context.Context, cl *cleanup, img, port string, env map[string]string) (string, error) {
	c, err := testcontainers.Run(ctx, img, testcontainers.WithExposedPorts(port), testcontainers.WithEnv(env),
		testcontainers.WithWaitStrategyAndDeadline(time.Minute, wait.ForListeningPort(port)))
	if c != nil {
		cl.add(func() { _ = testcontainers.TerminateContainer(c) })
	}
	if err != nil {
		return "", err
	}
	return hostPort(ctx, c, port)
}

func startPostgres(ctx context.Context, cl *cleanup) (string, error) {
	pg, err := testcontainers.Run(ctx, pgImage,
		testcontainers.WithEnv(map[string]string{"POSTGRES_PASSWORD": "dev", "POSTGRES_DB": "sandat"}),
		testcontainers.WithExposedPorts("5432/tcp"),
		testcontainers.WithWaitStrategyAndDeadline(3*time.Minute,
			wait.ForLog("database system is ready to accept connections").WithOccurrence(2),
			wait.ForListeningPort("5432/tcp")))
	if pg != nil {
		cl.add(func() { _ = testcontainers.TerminateContainer(pg) })
	}
	if err != nil {
		return "", fmt.Errorf("khởi động PostgreSQL: %w", err)
	}
	nap := exec.Command("bash", filepath.Join(repoRoot, "db", "nap-thu.sh"))
	nap.Env = append(os.Environ(), "PSQL=docker exec -i "+pg.GetContainerID()+" psql -U postgres -d sandat")
	if out, err := nap.CombinedOutput(); err != nil {
		return "", fmt.Errorf("nạp db/nap-thu.sh: %w\n%s", err, out)
	}
	hp, err := hostPort(ctx, pg, "5432/tcp")
	if err != nil {
		return "", err
	}
	if adminPool, err = pgxpool.New(ctx, "postgres://postgres:dev@"+hp+"/sandat?sslmode=disable"); err != nil {
		return "", err
	}
	cl.add(adminPool.Close)
	if _, err := adminPool.Exec(ctx, "ALTER ROLE svc_notification PASSWORD '"+svcPassword+"'"); err != nil {
		return "", fmt.Errorf("đặt mật khẩu tạm: %w", err)
	}
	return "postgres://svc_notification:" + svcPassword + "@" + hp + "/sandat?sslmode=disable", nil
}

// startMock dựng giả lập từ mã nguồn infra/mocks/<name> rồi chạy trên cổng tự do.
func startMock(ctx context.Context, cl *cleanup, name string, env map[string]string) (string, error) {
	dir, err := os.MkdirTemp("", name+"-mock-")
	if err != nil {
		return "", err
	}
	cl.add(func() { _ = os.RemoveAll(dir) })
	bin := filepath.Join(dir, name+"-mock")
	build := exec.Command("go", "build", "-o", bin, ".")
	build.Dir = filepath.Join(repoRoot, "infra", "mocks", name)
	build.Env = append(os.Environ(), "GOTOOLCHAIN=local", "GOWORK=off")
	if out, err := build.CombinedOutput(); err != nil {
		return "", fmt.Errorf("dựng giả lập %s: %w\n%s", name, err, out)
	}
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return "", err
	}
	addr := l.Addr().String()
	_ = l.Close()
	cmd := exec.CommandContext(ctx, bin)
	prefix := map[string]string{"zalo": "ZALO_MOCK_", "sms": "SMS_MOCK_"}[name]
	cmd.Env = append(os.Environ(), prefix+"ADDR="+addr)
	for k, v := range env {
		cmd.Env = append(cmd.Env, k+"="+v)
	}
	cmd.Stdout, cmd.Stderr = io.Discard, io.Discard
	if err := cmd.Start(); err != nil {
		return "", err
	}
	cl.add(func() { _ = cmd.Process.Kill(); _ = cmd.Wait() })
	url := "http://" + addr
	for deadline := time.Now().Add(20 * time.Second); time.Now().Before(deadline); time.Sleep(100 * time.Millisecond) {
		if resp, err := http.Get(url + "/healthz"); err == nil {
			_ = resp.Body.Close()
			if resp.StatusCode == http.StatusOK {
				return url, nil
			}
		}
	}
	return "", fmt.Errorf("giả lập %s không sẵn sàng", name)
}

// fakeCases là CaseAccessService giả: mọi hồ sơ có hai bên là công dân.
type fakeCases struct {
	txv1.UnimplementedCaseAccessServiceServer
}

const (
	citizenA = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"
	citizenB = "0193b8a4-7c1e-7d2a-9f3b-0000000000b2"
)

func (fakeCases) GetCaseAccessContext(_ context.Context, r *txv1.GetCaseAccessContextRequest) (*txv1.GetCaseAccessContextResponse, error) {
	a, b := citizenA, citizenB
	return &txv1.GetCaseAccessContextResponse{CaseId: r.GetCaseId(), CaseCode: "HS-2026-000777", CreatedByCitizenId: &a,
		Parties: []*txv1.CasePartyRef{{Id: "p1", CitizenId: &a}, {Id: "p2", CitizenId: &b}}}, nil
}

func startCases(cl *cleanup) (string, error) {
	lis, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return "", err
	}
	gs := grpc.NewServer()
	txv1.RegisterCaseAccessServiceServer(gs, cases)
	go func() { _ = gs.Serve(lis) }()
	cl.add(gs.Stop)
	return lis.Addr().String(), nil
}

// startJWKS phục vụ JWKS của một khoá RSA giả cho cả hai realm.
func startJWKS(cl *cleanup) (string, error) {
	var err error
	if signKey, err = rsa.GenerateKey(rand.Reader, 2048); err != nil {
		return "", err
	}
	b64 := func(b []byte) string { return base64.RawURLEncoding.EncodeToString(b) }
	jwks, _ := json.Marshal(map[string]any{"keys": []map[string]string{{
		"kty": "RSA", "kid": "k1", "use": "sig", "alg": "RS256",
		"n": b64(signKey.N.Bytes()), "e": b64(big.NewInt(int64(signKey.E)).Bytes()),
	}}})
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		_, _ = w.Write(jwks)
	}))
	cl.add(ts.Close)
	return ts.URL, nil
}

func citizenToken(t *testing.T, id string) string {
	t.Helper()
	tok := jwt.NewWithClaims(jwt.SigningMethodRS256, jwt.MapClaims{"iss": issuer, "exp": time.Now().Add(5 * time.Minute).Unix(),
		"citizen_id": id})
	tok.Header["kid"] = "k1"
	s, err := tok.SignedString(signKey)
	if err != nil {
		t.Fatal(err)
	}
	return s
}
