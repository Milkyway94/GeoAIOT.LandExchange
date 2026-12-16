//go:build integration

// Package itest chạy notification-service đầy đủ trong tiến trình với hạ tầng thật:
// PostgreSQL 16 + PostGIS nạp bằng db/nap-thu.sh (kết nối bằng svc_notification), RabbitMQ 4.1,
// Redis 7, Kafka (confluent-local), mailpit (SMTP), giả lập Zalo và SMS dựng từ mã nguồn
// infra/mocks/zalo, infra/mocks/sms, một CaseAccessService và AccessService (identity) giả và một
// JWKS giả trong tiến trình. Mẫu thông báo nạp bằng app.SeedTemplates (bản nháp do cán bộ soạn)
// rồi phát hành qua POST /admin/templates/.../publish bằng token cán bộ khác (QT-TP2).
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
	"strings"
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
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

	libcfg "gddd-cantho/libs/go/config"
	idv1 "gddd-cantho/libs/go/gen/proto/gddd/identity/v1"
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
	issuer       = "http://keycloak-gia-lap/realms/citizens"
	officerIss   = "http://keycloak-gia-lap/realms/officers"
	adminAud     = "gddd-admin-api"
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
	// Mô-đun rabbitmq chờ "Server startup complete" tối đa 60 giây; máy tải nặng không đủ (T4.29). Thay bằng hạn như
	// PostgreSQL.
	rc, err := tcrabbit.Run(ctx, rabbitImage, testcontainers.WithWaitStrategyAndDeadline(5*time.Minute,
		wait.ForLog(".*Server startup complete.*").AsRegexp().WithStartupTimeout(5*time.Minute)))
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
	txAddr, err := startGRPC(&cl)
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
		"GDDD_TRANSACTION_GRPC_ADDR": txAddr, "GDDD_IDENTITY_GRPC_ADDR": txAddr, "GDDD_OUTBOX_INTERVAL": "300ms",
		"GDDD_ZALO_BASE_URL": zaloURL, "GDDD_ZALO_ACCESS_TOKEN": zaloToken, "GDDD_ZALO_TIMEOUT": "3s",
		"GDDD_SMS_BASE_URL": smsURL, "GDDD_SMS_TOKEN": smsToken, "GDDD_SMS_BRANDNAME": brandname, "GDDD_SMS_TIMEOUT": "3s",
		"GDDD_EMAIL_SMTP_ADDR": smtpAddr, "GDDD_EMAIL_FROM": "khong-tra-loi@sangiaodichdatdai.cantho.gov.vn",
		"GDDD_EMAIL_REQUIRE_TLS": "false", "GDDD_EMAIL_TIMEOUT": "5s",
		// Bản triển khai giả lập khác Cần Thơ: mẫu khởi tạo phải lấy tên địa phương từ cấu hình (M-22).
		"GDDD_LOCALITY_NAME": "tỉnh Thử Nghiệm", "GDDD_LOCALITY_SHORT_NAME": "Thử Nghiệm",
		"GDDD_AUTH_CITIZEN_ISSUER": issuer, "GDDD_AUTH_CITIZEN_JWKS_URL": jwksURL,
		"GDDD_AUTH_OFFICER_ISSUER": officerIss, "GDDD_AUTH_OFFICER_JWKS_URL": jwksURL, "GDDD_AUTH_OFFICER_AUDIENCE": adminAud,
	})
	if err != nil {
		return 0, err
	}
	logger, err := golog.New(io.MultiWriter(logs), golog.Options{Service: "notification-service", Environment: "dev", Level: "debug"})
	if err != nil {
		return 0, err
	}
	if err := app.SeedTemplates(ctx, cfg, officerAdmin, logger); err != nil {
		return 0, fmt.Errorf("nạp mẫu khởi tạo: %w", err)
	}
	// Giả lập CSDL đã nạp ở T4.11: hai mẫu hạn yêu cầu mang chủ đề tạm case_state; lần nạp sau đổi sang
	// privacy_request (db/notification V005, task T4.17). privacy_test.go kiểm topic của thông báo.
	if _, err := adminPool.Exec(ctx, `UPDATE notification.notification_template SET topic = 'case_state'
		WHERE code IN ('privacy_request_due_soon', 'privacy_request_overdue')`); err != nil {
		return 0, fmt.Errorf("đặt chủ đề tạm: %w", err)
	}
	if err := app.SeedTemplates(ctx, cfg, officerAdmin, logger); err != nil {
		return 0, fmt.Errorf("nạp mẫu khởi tạo lần hai phải không lỗi: %w", err)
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
	if err := publishSeeds(ctx); err != nil {
		return 0, err
	}
	return m.Run(), nil
}

// publishSeeds phát hành bản nháp khởi tạo bằng token lãnh đạo (người soạn là quản trị).
func publishSeeds(ctx context.Context) error {
	rows, err := adminPool.Query(ctx, `SELECT template_code, id::text FROM notification.notification_template_version WHERE status = 'draft'`)
	if err != nil {
		return err
	}
	drafts := map[string]string{}
	for rows.Next() {
		var code, id string
		if err := rows.Scan(&code, &id); err != nil {
			return err
		}
		drafts[code] = id
	}
	rows.Close()
	if len(drafts) != 8 {
		return fmt.Errorf("phải có tám bản nháp khởi tạo (T3.8 thêm case_party_linked, T4.11 thêm hai mẫu privacy_request_*, "+
			"T4.17 thêm periodic_report_overdue), có %d", len(drafts))
	}
	tok, err := signOfficer("kc-leader", "sid-leader")
	if err != nil {
		return err
	}
	for code, id := range drafts {
		req, _ := http.NewRequest("POST", apiURL+"/api/v1/admin/templates/"+code+"/drafts/"+id+"/publish",
			bytes.NewReader([]byte(`{"effective_from":null,"publish_note":"Phát hành mẫu khởi tạo"}`)))
		req.Header.Set("Authorization", "Bearer "+tok)
		resp, err := http.DefaultClient.Do(req)
		if err != nil {
			return err
		}
		body, _ := io.ReadAll(resp.Body)
		_ = resp.Body.Close()
		if resp.StatusCode != http.StatusOK {
			return fmt.Errorf("phát hành %s: %d %s", code, resp.StatusCode, body)
		}
	}
	return nil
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
	// Một sự kiện service bỏ qua trên mỗi topic: gddd.domain.case, gddd.domain.security,
	// gddd.domain.privacy_request, gddd.domain.periodic_report (tiêu thụ; tên sự kiện thăm dò không có trong catalog,
	// handler bỏ qua),
	// gddd.domain.audit (service phát audit.entry_recorded).
	for _, name := range []string{"case.created", "security.alert_raised", "privacy_request.topic_probe", "periodic_report.topic_probe",
		"audit.anchor_confirmed"} {
		if err := prod.Publish(ctx, id, kafka.Envelope{EventID: kafka.NewEventID(), EventName: name, EventVersion: 1,
			OccurredAt: time.Now().UTC(), AggregateType: "transaction_case", AggregateID: id,
			Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"}, Payload: json.RawMessage(`{"case_id":"` + id + `"}`)}); err != nil {
			return err
		}
	}
	return nil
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
		testcontainers.WithWaitStrategyAndDeadline(5*time.Minute,
			wait.ForLog("database system is ready to accept connections").WithOccurrence(2).WithStartupTimeout(5*time.Minute),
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

// Cán bộ giả (sub → officer.id, mã quyền). kc-both có cả quyền soạn và phát hành để kiểm chặn tự
// phát hành (QT-TP2, QT-NW2); kc-admin soạn được tin nhưng không phát hành (AC-008).
const (
	officerAdmin  = "0193b8a4-7c1e-7d2a-9f3b-00000000e001"
	officerLeader = "0193b8a4-7c1e-7d2a-9f3b-00000000e002"
	officerBoth   = "0193b8a4-7c1e-7d2a-9f3b-00000000e003"
	officerOwner  = "0193b8a4-7c1e-7d2a-9f3b-00000000e004"
)

var officers = map[string]struct {
	id    string
	perms []string
}{
	"kc-admin":  {officerAdmin, []string{"template.read", "template.draft", "news.draft"}},
	"kc-leader": {officerLeader, []string{"template.read", "template.publish", "news.publish"}},
	"kc-both":   {officerBoth, []string{"template.read", "template.draft", "template.publish", "news.draft", "news.publish"}},
	"kc-owner":  {officerOwner, nil},
}

// fakeIdentity là AccessService giả. Công dân A chọn sms, email cho chủ đề case_state; công dân B
// không có lựa chọn kênh ngoài (NOT_FOUND ở GetCitizenContactPreferences).
type fakeIdentity struct {
	idv1.UnimplementedAccessServiceServer
}

func (fakeIdentity) GetOfficerAccessContextByExternalId(_ context.Context, r *idv1.GetOfficerAccessContextByExternalIdRequest) (*idv1.GetOfficerAccessContextByExternalIdResponse, error) {
	o, ok := officers[r.GetExternalId()]
	if !ok {
		return nil, status.Error(codes.NotFound, "không có cán bộ")
	}
	active := r.GetSid() != "sid-revoked"
	return &idv1.GetOfficerAccessContextByExternalIdResponse{SessionActive: &active,
		AccessContext: &idv1.GetOfficerAccessContextResponse{OfficerId: o.id, AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE,
			Roles: []*idv1.OfficerRole{{RoleCode: "unit_leader"}}, PermissionCodes: o.perms}}, nil
}

func (fakeIdentity) ResolveCitizenBySubject(_ context.Context, r *idv1.ResolveCitizenBySubjectRequest) (*idv1.ResolveCitizenBySubjectResponse, error) {
	id, ok := map[string]string{"vneid-a": citizenA, "vneid-b": citizenB}[r.GetVneidSubjectId()]
	if !ok {
		return nil, status.Error(codes.NotFound, "không có công dân")
	}
	return &idv1.ResolveCitizenBySubjectResponse{CitizenId: id, AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE}, nil
}

func (fakeIdentity) GetCitizenContactPreferences(_ context.Context, r *idv1.GetCitizenContactPreferencesRequest) (*idv1.GetCitizenContactPreferencesResponse, error) {
	if r.GetCitizenId() != citizenA {
		return nil, status.Error(codes.NotFound, "không có công dân")
	}
	p, e := phone, email
	return &idv1.GetCitizenContactPreferencesResponse{CitizenId: citizenA, AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE,
		NotificationChannels: []string{"in_app", "sms", "email"}, NotificationTopics: []string{"case_state"}, Phone: &p, Email: &e}, nil
}

// officerNames là họ tên, đơn vị cán bộ giả trả qua BatchGetOfficerNames.
var officerNames = map[string][2]string{
	officerLeader: {"Trần Thị Lãnh Đạo", "Văn phòng Đăng ký đất đai"},
	officerBoth:   {"Phạm Văn Soạn", "Văn phòng Đăng ký đất đai"},
}

func (fakeIdentity) BatchGetOfficerNames(_ context.Context, r *idv1.BatchGetOfficerNamesRequest) (*idv1.BatchGetOfficerNamesResponse, error) {
	if len(r.GetOfficerIds()) > 200 {
		return nil, status.Error(codes.InvalidArgument, "quá 200 id")
	}
	out := &idv1.BatchGetOfficerNamesResponse{}
	for _, id := range r.GetOfficerIds() {
		if n, ok := officerNames[id]; ok {
			out.Officers = append(out.Officers, &idv1.OfficerName{OfficerId: id, FullName: n[0], UnitName: n[1],
				AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE})
		}
	}
	return out, nil
}

// privacyUnit là phường, xã giả có lãnh đạo đơn vị officerLeader; phường, xã khác không có ai.
const privacyUnit = "31117"

func (fakeIdentity) ListOfficersForAssignment(_ context.Context, r *idv1.ListOfficersForAssignmentRequest) (*idv1.ListOfficersForAssignmentResponse, error) {
	if r.GetRoleCode() != "unit_leader" || r.GetAdminUnitCode() != privacyUnit {
		return &idv1.ListOfficersForAssignmentResponse{}, nil
	}
	n := officerNames[officerLeader]
	return &idv1.ListOfficersForAssignmentResponse{Officers: []*idv1.OfficerName{{OfficerId: officerLeader, FullName: n[0], UnitName: n[1],
		AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE}}}, nil
}

// cityWideLeader là lãnh đạo có phạm vi toàn thành phố trả về từ ListCityWideOfficersByRole (giả lập).
const cityWideLeader = officerLeader

func (fakeIdentity) ListCityWideOfficersByRole(_ context.Context, r *idv1.ListCityWideOfficersByRoleRequest) (*idv1.ListCityWideOfficersByRoleResponse, error) {
	if r.GetRoleCode() != "unit_leader" {
		return &idv1.ListCityWideOfficersByRoleResponse{}, nil
	}
	n := officerNames[cityWideLeader]
	return &idv1.ListCityWideOfficersByRoleResponse{Officers: []*idv1.OfficerName{{OfficerId: cityWideLeader, FullName: n[0],
		UnitName: n[1], AccountStatus: idv1.AccountStatus_ACCOUNT_STATUS_ACTIVE}}}, nil
}

// startGRPC phục vụ CaseAccessService và AccessService giả trên một cổng.
func startGRPC(cl *cleanup) (string, error) {
	lis, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return "", err
	}
	gs := grpc.NewServer()
	txv1.RegisterCaseAccessServiceServer(gs, cases)
	idv1.RegisterAccessServiceServer(gs, fakeIdentity{})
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

func sign(claims jwt.MapClaims) (string, error) {
	tok := jwt.NewWithClaims(jwt.SigningMethodRS256, claims)
	tok.Header["kid"] = "k1"
	return tok.SignedString(signKey)
}

// citizenToken ký token realm công dân mang vneid_subject_id (không mang citizen.id).
func citizenToken(t *testing.T, subject string) string {
	t.Helper()
	s, err := sign(jwt.MapClaims{"iss": issuer, "exp": time.Now().Add(5 * time.Minute).Unix(), "vneid_subject_id": subject})
	if err != nil {
		t.Fatal(err)
	}
	return s
}

func signOfficer(sub, sid string) (string, error) {
	return sign(jwt.MapClaims{"iss": officerIss, "aud": adminAud, "exp": time.Now().Add(5 * time.Minute).Unix(),
		"sub": sub, "sid": sid, "name": "Cán bộ " + sub})
}

func officerToken(t *testing.T, sub string) string {
	t.Helper()
	s, err := signOfficer(sub, "sid-"+strings.TrimPrefix(sub, "kc-"))
	if err != nil {
		t.Fatal(err)
	}
	return s
}
