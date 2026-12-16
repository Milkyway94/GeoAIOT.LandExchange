//go:build integration

// Package itest chạy blockchain-service với hạ tầng thật: PostgreSQL 16 + PostGIS nạp bằng
// db/nap-thu.sh, kết nối bằng tài khoản svc_blockchain; Kafka (testcontainers); giả lập TSA dựng từ
// mã nguồn infra/mocks/tsa. Mọi container dọn sau test, không map cổng cố định.
package itest

import (
	"context"
	"crypto/sha256"
	"encoding/json"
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

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/anchoring"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/integrity"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

const (
	pgImage    = "postgis/postgis:16-3.4"
	kafkaImage = "confluentinc/confluent-local:7.7.1"
	// Mật khẩu tạm đặt trong test cho svc_blockchain (db tạo role với PASSWORD NULL).
	svcPassword = "mat-khau-tam-kiem-thu"
	pepper      = "muoi-kiem-thu-0123456789"
)

var (
	repoRoot  string
	adminPool *pgxpool.Pool // tài khoản postgres: dọn bảng, giả lập kẻ sửa dữ liệu, kiểm kết quả
	svcURL    string
	brokers   []string
	tsaURL    string
	trustFile string
)

func discard() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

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
		// Mỗi chiến lược chờ có hạn riêng mặc định 60 giây, ngắn hơn hạn chung: máy tải nặng thì PostGIS khởi tạo quá
		// 60 giây. Đặt hạn riêng bằng hạn chung như notification, integration-gateway.
		testcontainers.WithWaitStrategyAndDeadline(5*time.Minute,
			wait.ForLog("database system is ready to accept connections").WithOccurrence(2).WithStartupTimeout(5*time.Minute),
			wait.ForListeningPort("5432/tcp").WithStartupTimeout(5*time.Minute)))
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
	if _, err := adminPool.Exec(ctx, "ALTER ROLE svc_blockchain PASSWORD '"+svcPassword+"'"); err != nil {
		return 0, fmt.Errorf("đặt mật khẩu tạm: %w", err)
	}
	svcURL = "postgres://svc_blockchain:" + svcPassword + "@" + hp + "/sandat?sslmode=disable"

	kc, err := tckafka.Run(ctx, kafkaImage, tckafka.WithClusterID("itest-blockchain"))
	if kc != nil {
		defer func() { _ = testcontainers.TerminateContainer(kc) }()
	}
	if err != nil {
		return 0, fmt.Errorf("khởi động Kafka: %w", err)
	}
	if brokers, err = kc.Brokers(ctx); err != nil {
		return 0, err
	}

	stop, err := startTSAMock(ctx)
	if err != nil {
		return 0, err
	}
	defer stop()
	return m.Run(), nil
}

// startTSAMock dựng giả lập TSA từ mã nguồn infra/mocks/tsa, chạy trên cổng tự do, lấy chứng thư
// gốc giả lập làm tập tin cậy.
func startTSAMock(ctx context.Context) (func(), error) {
	dir, err := os.MkdirTemp("", "tsa-mock-")
	if err != nil {
		return nil, err
	}
	bin := filepath.Join(dir, "tsa-mock")
	build := exec.Command("go", "build", "-o", bin, ".")
	build.Dir = filepath.Join(repoRoot, "infra", "mocks", "tsa")
	build.Env = append(os.Environ(), "GOTOOLCHAIN=local", "GOWORK=off")
	if out, err := build.CombinedOutput(); err != nil {
		return nil, fmt.Errorf("dựng giả lập TSA: %w\n%s", err, out)
	}
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	addr := l.Addr().String()
	_ = l.Close()
	cmd := exec.CommandContext(ctx, bin)
	cmd.Env = append(os.Environ(), "TSA_MOCK_ADDR="+addr)
	cmd.Stdout, cmd.Stderr = io.Discard, io.Discard
	if err := cmd.Start(); err != nil {
		return nil, err
	}
	stop := func() {
		_ = cmd.Process.Kill()
		_ = cmd.Wait()
		_ = os.RemoveAll(dir)
	}
	base := "http://" + addr
	deadline := time.Now().Add(20 * time.Second)
	for time.Now().Before(deadline) {
		resp, err := http.Get(base + "/ca.pem")
		if err == nil {
			body, _ := io.ReadAll(resp.Body)
			_ = resp.Body.Close()
			if resp.StatusCode == http.StatusOK {
				trustFile = filepath.Join(dir, "ca.pem")
				if err := os.WriteFile(trustFile, body, 0o600); err != nil {
					stop()
					return nil, err
				}
				tsaURL = base
				return stop, nil
			}
		}
		time.Sleep(100 * time.Millisecond)
	}
	stop()
	return nil, fmt.Errorf("giả lập TSA không sẵn sàng tại %s", addr)
}

func setScenario(t *testing.T, scenario string) {
	t.Helper()
	req, _ := http.NewRequest(http.MethodPut, tsaURL+"/mock/scenario", strings.NewReader(`{"scenario":"`+scenario+`"}`))
	resp, err := http.DefaultClient.Do(req)
	if err != nil || resp.StatusCode != http.StatusOK {
		t.Fatalf("đặt kịch bản TSA %s: %v", scenario, err)
	}
	_ = resp.Body.Close()
	t.Cleanup(func() {
		req, _ := http.NewRequest(http.MethodPut, tsaURL+"/mock/scenario", strings.NewReader(`{"scenario":"normal"}`))
		if resp, err := http.DefaultClient.Do(req); err == nil {
			_ = resp.Body.Close()
		}
	})
}

// env là service đã nối với hạ tầng thật.
type env struct {
	st       *store.Store
	tsa      *tsa.Client
	layers   []ledger.Layer
	handler  *ingest.Handler
	worker   *anchoring.Worker
	verifier *integrity.Verifier
	registry *ledger.Registry
}

// reset dọn các bảng của schema blockchain (tài khoản postgres; service không có quyền xoá).
func reset(t *testing.T) {
	t.Helper()
	if _, err := adminPool.Exec(context.Background(), `TRUNCATE blockchain.verification_code, blockchain.anchor_record_link, blockchain.blockchain_anchor,
		blockchain.transaction_hash_chain, blockchain.audit_log, blockchain.outbox_event CASCADE`); err != nil {
		t.Fatal(err)
	}
}

func newEnv(t *testing.T, primary ledger.Network, secondary *ledger.Network) *env {
	t.Helper()
	return newEnvWith(t, primary, secondary, &ledger.BesuAdapter{})
}

// newEnvWith như newEnv, với hiện thực lớp Besu cho trước (task T5.3: đầu nối mạng thử thật).
func newEnvWith(t *testing.T, primary ledger.Network, secondary *ledger.Network, besu ledger.Adapter) *env {
	t.Helper()
	reset(t)
	st, err := store.Open(context.Background(), svcURL, "")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(st.Close)
	trust, err := tsa.LoadTrustPool(trustFile)
	if err != nil {
		t.Fatal(err)
	}
	layers, err := ledger.Layers(primary, secondary)
	if err != nil {
		t.Fatal(err)
	}
	reg, err := ledger.NewRegistry(ledger.LocalHashStore{Chain: st}, besu, ledger.NDAChainAdapter{})
	if err != nil {
		t.Fatal(err)
	}
	client := &tsa.Client{URL: tsaURL + "/tsa", HTTP: &http.Client{Timeout: 5 * time.Second}, Trust: trust}
	e := &env{st: st, tsa: client, layers: layers, registry: reg}
	immediate := map[ledger.RecordType]bool{}
	for _, rt := range ledger.MandatoryImmediate {
		immediate[rt] = true
	}
	e.handler = &ingest.Handler{Store: st, TSA: &tsa.LinkStamper{TSA: client, Cooldown: time.Nanosecond}, Layers: layers, Immediate: immediate,
		Pepper: []byte(pepper), Backoff: func(int) time.Duration { return 20 * time.Millisecond }, Logger: discard()}
	e.worker = &anchoring.Worker{Store: st, Registry: reg, TSA: client, Layers: layers, BatchInterval: time.Hour, MaxRecords: 1000,
		PollInterval: time.Hour, Backoff: func(int) time.Duration { return 0 }, Logger: discard()}
	e.verifier = &integrity.Verifier{Store: st, TSATrust: trust, Interval: time.Hour, Logger: discard()}
	return e
}

// stampSubmit chạy như một lượt của worker.Run: đóng dấu mức lô trước, rồi gửi lô. Lô local_hash_chain
// chỉ được xác nhận khi đã có dấu mức lô (task T2.3f).
func stampSubmit(ctx context.Context, e *env) error {
	if _, err := e.worker.StampOnce(ctx); err != nil {
		return err
	}
	return e.worker.SubmitOnce(ctx)
}

var seqID = 0

// uuidFor sinh UUID chữ thường cố định theo nhãn (đủ cho kiểm thử).
func uuidFor(label string) string {
	h := sha256.Sum256([]byte(label))
	b := h[:16]
	b[6] = (b[6] & 0x0f) | 0x70
	b[8] = (b[8] & 0x3f) | 0x80
	return fmt.Sprintf("%x-%x-%x-%x-%x", b[0:4], b[4:6], b[6:8], b[8:10], b[10:16])
}

// event dựng một audit.entry_recorded. recordType rỗng thì không có ledger_record.
func event(label, category, recordType, mode string) kafka.Envelope {
	seqID++
	officer := uuidFor("officer-" + label)
	rid := "req-" + label
	var lr any
	if recordType != "" {
		h := sha256.Sum256([]byte("ban-tuan-tu-hoa-chuan-" + label))
		lr = map[string]any{"record_type": recordType, "record_id": uuidFor("record-" + label),
			"source_table": "case_state_history", "record_hash": fmt.Sprintf("%x", h[:])}
	}
	p, _ := json.Marshal(map[string]any{"category": category, "action_code": "case.approve", "action_label": "Duyệt hồ sơ",
		"actor_role_code": "verification_officer", "target_type": "transaction_case", "target_id": uuidFor("case-" + label),
		"target_label": "CT-GIA-LAP-" + label, "result": "success", "admin_unit_code": nil, "client_ip": "10.0.0.5",
		"user_agent": nil, "session_id": nil, "details": map[string]any{"ghi_chu": "dữ liệu giả lập"}, "is_sensitive": false,
		"anchor_mode": mode, "ledger_record": lr})
	return kafka.Envelope{EventID: uuidFor("event-" + label), EventName: ingest.EventName, EventVersion: 1,
		OccurredAt:    time.Date(2026, 12, 12, 9, 0, seqID, 0, time.UTC),
		AggregateType: "audit_log", AggregateID: uuidFor("audit-" + label),
		Actor: kafka.Actor{Kind: kafka.ActorOfficer, ID: &officer, Label: "Cán bộ giả lập"}, RequestID: &rid, Payload: p}
}

func recordHashOf(label string) []byte {
	h := sha256.Sum256([]byte("ban-tuan-tu-hoa-chuan-" + label))
	return h[:]
}

func queryInt(t *testing.T, sql string, args ...any) int {
	t.Helper()
	var n int
	if err := adminPool.QueryRow(context.Background(), sql, args...).Scan(&n); err != nil {
		t.Fatal(err)
	}
	return n
}

// tamper giả lập kẻ có quyền chủ CSDL sửa một mắt chuỗi giữa chuỗi (gỡ trigger bất biến tạm thời).
func tamper(t *testing.T, seq int64) {
	t.Helper()
	_, err := adminPool.Exec(context.Background(), `
		ALTER TABLE blockchain.transaction_hash_chain DISABLE TRIGGER trg_thc_immutable;
		UPDATE blockchain.transaction_hash_chain SET record_hash = sha256(record_hash) WHERE seq = `+fmt.Sprint(seq)+`;
		ALTER TABLE blockchain.transaction_hash_chain ENABLE TRIGGER trg_thc_immutable;`)
	if err != nil {
		t.Fatal(err)
	}
}
