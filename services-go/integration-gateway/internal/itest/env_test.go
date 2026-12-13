//go:build integration

// Package itest chạy service với hạ tầng thật: PostgreSQL 16 + PostGIS nạp bằng db/nap-thu.sh và
// kết nối bằng tài khoản svc_integration_gateway, Kafka (testcontainers), giả lập iLIS dựng từ
// mã nguồn infra/mocks/ilis, và một LandParcelService giả trong tiến trình đọc cùng bộ dữ liệu
// giả lập của infra/mocks/ilis/data.
package itest

import (
	"context"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/jackc/pgx/v5/pgxpool"
	"github.com/testcontainers/testcontainers-go"
	tckafka "github.com/testcontainers/testcontainers-go/modules/kafka"
	"github.com/testcontainers/testcontainers-go/wait"
	"google.golang.org/grpc"

	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
)

const (
	pgImage    = "postgis/postgis:16-3.4"
	kafkaImage = "confluentinc/confluent-local:7.7.1"
	redisImage = "redis:7-alpine"
	// Mật khẩu tạm đặt trong test cho svc_integration_gateway (db tạo role với PASSWORD NULL).
	svcPassword = "mat-khau-tam-kiem-thu"
	mockToken   = "ma-gia-lap-kiem-thu"
	pepper      = "muoi-kiem-thu-0123456789"
)

var (
	repoRoot  string
	adminPool *pgxpool.Pool // tài khoản postgres, chỉ để dọn bảng và kiểm kết quả
	svcURL    string
	brokers   []string
	redisURL  string
	mockURL   string
	lpAddr    string
	lpFake    *fakeLandParcel
)

func discard() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

// pgStartup là hạn khởi động PostGIS (khởi tạo cụm, nạp phần mở rộng); máy tải nặng có thể quá 3 phút.
const pgStartup = 10 * time.Minute

func TestMain(m *testing.M) {
	code, err := setup(m)
	if err != nil {
		fmt.Fprintln(os.Stderr, "dựng môi trường kiểm thử tích hợp:", err)
		os.Exit(1)
	}
	os.Exit(code)
}

func setup(m *testing.M) (int, error) {
	ctx := context.Background()
	var err error
	if repoRoot, err = filepath.Abs(filepath.Join("..", "..", "..", "..")); err != nil {
		return 0, err
	}

	pg, err := testcontainers.Run(ctx, pgImage,
		testcontainers.WithEnv(map[string]string{"POSTGRES_PASSWORD": "dev", "POSTGRES_DB": "sandat"}),
		testcontainers.WithExposedPorts("5432/tcp"),
		testcontainers.WithWaitStrategyAndDeadline(pgStartup,
			// Hạn riêng của từng chiến lược mặc định 60s; máy tải nặng thì PostGIS khởi tạo chậm hơn.
			wait.ForLog("database system is ready to accept connections").WithOccurrence(2).WithStartupTimeout(pgStartup),
			wait.ForListeningPort("5432/tcp").WithStartupTimeout(pgStartup)))
	if pg != nil {
		defer func() { _ = testcontainers.TerminateContainer(pg) }()
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động PostgreSQL: %w", err)
	}
	nap := exec.Command("bash", filepath.Join(repoRoot, "db", "nap-thu.sh"))
	nap.Env = append(os.Environ(), "PSQL=docker exec -i "+pg.GetContainerID()+" psql -U postgres -d sandat")
	if out, err := nap.CombinedOutput(); err != nil {
		return 0, fmt.Errorf("nạp db/nap-thu.sh: %w\n%s", err, out)
	}
	host, err := pg.Host(ctx)
	if err != nil {
		return 0, err
	}
	port, err := pg.MappedPort(ctx, "5432/tcp")
	if err != nil {
		return 0, err
	}
	hp := net.JoinHostPort(host, port.Port())
	adminPool, err = pgxpool.New(ctx, "postgres://postgres:dev@"+hp+"/sandat?sslmode=disable")
	if err != nil {
		return 0, err
	}
	defer adminPool.Close()
	if _, err := adminPool.Exec(ctx, "ALTER ROLE svc_integration_gateway PASSWORD '"+svcPassword+"'"); err != nil {
		return 0, fmt.Errorf("đặt mật khẩu tạm: %w", err)
	}
	svcURL = "postgres://svc_integration_gateway:" + svcPassword + "@" + hp + "/sandat?sslmode=disable"

	kc, err := tckafka.Run(ctx, kafkaImage, tckafka.WithClusterID("itest-integration-gateway"))
	if kc != nil {
		defer func() { _ = testcontainers.TerminateContainer(kc) }()
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động Kafka: %w", err)
	}
	if brokers, err = kc.Brokers(ctx); err != nil {
		return 0, err
	}

	rc, err := testcontainers.Run(ctx, redisImage, testcontainers.WithExposedPorts("6379/tcp"),
		testcontainers.WithWaitStrategyAndDeadline(time.Minute, wait.ForListeningPort("6379/tcp")))
	if rc != nil {
		defer func() { _ = testcontainers.TerminateContainer(rc) }()
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động Redis: %w", err)
	}
	rhost, err := rc.Host(ctx)
	if err != nil {
		return 0, err
	}
	rport, err := rc.MappedPort(ctx, "6379/tcp")
	if err != nil {
		return 0, err
	}
	redisURL = "redis://" + net.JoinHostPort(rhost, rport.Port()) + "/0"

	stopMock, err := startMock(ctx)
	if err != nil {
		return 0, err
	}
	defer stopMock()

	lpFake, err = loadFakeLandParcel(filepath.Join(repoRoot, "infra", "mocks", "ilis", "data"), pepper)
	if err != nil {
		return 0, err
	}
	lis, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return 0, err
	}
	gs := grpc.NewServer()
	lpv1.RegisterLandParcelServiceServer(gs, lpFake)
	go func() { _ = gs.Serve(lis) }()
	defer gs.Stop()
	lpAddr = lis.Addr().String()

	return m.Run(), nil
}

// startMock dựng giả lập iLIS từ mã nguồn infra/mocks/ilis rồi chạy trên cổng tự do, với độ trễ
// ngắn cho kịch bản timeout và slow.
func startMock(ctx context.Context) (func(), error) {
	dir, err := os.MkdirTemp("", "ilis-mock-")
	if err != nil {
		return nil, err
	}
	bin := filepath.Join(dir, "ilis-mock")
	build := exec.Command("go", "build", "-o", bin, ".")
	build.Dir = filepath.Join(repoRoot, "infra", "mocks", "ilis")
	build.Env = append(os.Environ(), "GOTOOLCHAIN=local", "GOWORK=off")
	if out, err := build.CombinedOutput(); err != nil {
		return nil, fmt.Errorf("dựng giả lập iLIS: %w\n%s", err, out)
	}
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	addr := l.Addr().String()
	_ = l.Close()
	cmd := exec.CommandContext(ctx, bin)
	cmd.Env = append(os.Environ(), "ILIS_MOCK_ADDR="+addr, "ILIS_MOCK_TOKEN="+mockToken,
		"ILIS_MOCK_TIMEOUT_DELAY=1s", "ILIS_MOCK_SLOW_DELAY=1100ms", "ILIS_MOCK_FLAKY_FAIL_COUNT=2")
	cmd.Stdout, cmd.Stderr = io.Discard, io.Discard
	if err := cmd.Start(); err != nil {
		return nil, err
	}
	stop := func() {
		_ = cmd.Process.Kill()
		_ = cmd.Wait()
		_ = os.RemoveAll(dir)
	}
	mockURL = "http://" + addr
	deadline := time.Now().Add(20 * time.Second)
	for time.Now().Before(deadline) {
		resp, err := http.Get(mockURL + "/healthz")
		if err == nil {
			_ = resp.Body.Close()
			if resp.StatusCode == http.StatusOK {
				return stop, nil
			}
		}
		time.Sleep(100 * time.Millisecond)
	}
	stop()
	return nil, fmt.Errorf("giả lập iLIS không sẵn sàng tại %s", addr)
}

// reset dọn các bảng tích hợp giữa các test (tài khoản postgres; service không có quyền DELETE).
func reset(t *testing.T) {
	t.Helper()
	_, err := adminPool.Exec(context.Background(), `TRUNCATE land_parcel.integration_webhook_receipt, land_parcel.integration_call_log,
		land_parcel.integration_outbox_event, land_parcel.sync_error_queue, land_parcel.sync_job CASCADE;
		UPDATE land_parcel.integration_endpoint SET status = 'not_connected', circuit_state = 'closed',
		avg_latency_ms = NULL, pending_error_count = 0 WHERE code = 'ilis'`)
	if err != nil {
		t.Fatal(err)
	}
}

func queryStrings(t *testing.T, sql string, args ...any) []string {
	t.Helper()
	rows, err := adminPool.Query(context.Background(), sql, args...)
	if err != nil {
		t.Fatal(err)
	}
	defer rows.Close()
	var out []string
	for rows.Next() {
		var s *string
		if err := rows.Scan(&s); err != nil {
			t.Fatal(err)
		}
		if s == nil {
			out = append(out, "<null>")
		} else {
			out = append(out, *s)
		}
	}
	if err := rows.Err(); err != nil {
		t.Fatal(err)
	}
	return out
}

func queryInt(t *testing.T, sql string, args ...any) int {
	t.Helper()
	var n int
	if err := adminPool.QueryRow(context.Background(), sql, args...).Scan(&n); err != nil {
		t.Fatal(err)
	}
	return n
}

func joined(v []string) string { return strings.Join(v, ",") }
