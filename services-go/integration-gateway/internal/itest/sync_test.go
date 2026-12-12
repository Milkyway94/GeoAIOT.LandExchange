//go:build integration

package itest

import (
	"context"
	"net/http"
	"strconv"
	"strings"
	"sync"
	"testing"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"

	"gddd-cantho/services-go/integration-gateway/internal/config"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/monitor"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/syncer"
)

// scenarioTransport gắn header chọn kịch bản của giả lập iLIS.
type scenarioTransport struct {
	scenario, target string
}

func (s scenarioTransport) RoundTrip(r *http.Request) (*http.Response, error) {
	r = r.Clone(r.Context())
	r.Header.Set("X-Mock-Scenario", s.scenario)
	if s.target != "" {
		r.Header.Set("X-Mock-Target", s.target)
	}
	return http.DefaultTransport.RoundTrip(r)
}

type env struct {
	store  *store.Store
	client *ilis.Client
	mon    *monitor.Monitor
	syncer *syncer.Syncer
	reader *platform.GRPCReader
	mu     sync.Mutex
	sleeps []time.Duration
}

func (e *env) slept() []time.Duration {
	e.mu.Lock()
	defer e.mu.Unlock()
	return append([]time.Duration(nil), e.sleeps...)
}

// newEnv dựng đúng các thành phần như cmd/integration-gateway, chỉ thay hàm chờ giữa các lần
// thử lại bằng hàm ghi nhận (lịch lùi thật 30s…2h không chờ trong test).
func newEnv(t *testing.T, scenario, target string) *env {
	t.Helper()
	return newEnvTimeout(t, scenario, target, 400*time.Millisecond)
}

func newEnvTimeout(t *testing.T, scenario, target string, timeout time.Duration) *env {
	t.Helper()
	reset(t)
	ctx := context.Background()
	st, err := store.Open(ctx, svcURL)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(st.Close)
	ep, err := st.Endpoint(ctx, ilis.EndpointCode)
	if err != nil {
		t.Fatal(err)
	}
	e := &env{store: st}
	e.mon = monitor.New(ilis.EndpointCode, st, st, time.Duration(ep.LatencyWarningMs)*time.Millisecond,
		ep.Status, ilis.CircuitState(ep.CircuitState), discard(), nil)
	transport, _ := config.ParseDurations([]string{"30s", "2m", "8m", "30m", "2h"})
	rate, _ := config.ParseDurations([]string{"5m", "15m", "30m", "1h", "2h"})
	e.client, err = ilis.NewClient(ilis.Options{
		BaseURL: mockURL, BearerToken: mockToken, Timeout: timeout, RatePerSec: 200, RateBurst: 50,
		Policy:    ilis.Policy{TransportBackoff: transport, RateLimitBackoff: rate, JitterPercent: 20},
		Breaker:   ilis.NewBreaker(100, time.Minute, nil, e.mon.OnCircuitChange),
		Observer:  e.mon,
		Transport: scenarioTransport{scenario: scenario, target: target},
		Sleep: func(ctx context.Context, d time.Duration) error {
			e.mu.Lock()
			e.sleeps = append(e.sleeps, d)
			e.mu.Unlock()
			return ctx.Err()
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	conn, err := grpc.NewClient(lpAddr, grpc.WithTransportCredentials(insecure.NewCredentials()))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = conn.Close() })
	e.reader = platform.NewGRPCReader(conn)
	e.syncer = &syncer.Syncer{Ilis: e.client, Platform: e.reader, Store: st, PageSize: 3,
		AreaThresholdBP: 50, Pepper: pepper, Logger: discard()}
	return e
}

func (e *env) runFull(t *testing.T) store.JobResult {
	t.Helper()
	ctx := context.Background()
	if _, err := e.syncer.Enqueue(ctx, syncer.JobFull, syncer.TriggerSched); err != nil {
		t.Fatal(err)
	}
	ran, res, err := e.syncer.RunNext(ctx)
	if err != nil || !ran {
		t.Fatalf("ran=%v err=%v", ran, err)
	}
	return res
}

// Mọi dòng nhật ký gọi kết nối phải đạt CHECK che dữ liệu và không chứa số Giấy chứng nhận,
// số định danh dạng rõ.
func assertCallLogMasked(t *testing.T) {
	t.Helper()
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE NOT masking_applied OR payload_capture <> 'none'`); n != 0 {
		t.Fatalf("%d dòng nhật ký chưa che", n)
	}
	for _, p := range queryStrings(t, `SELECT request_path_masked FROM land_parcel.integration_call_log`) {
		if strings.Contains(p, "GL 0") || strings.Contains(p, "GL%20") || strings.Contains(p, "9990000") {
			t.Fatalf("đường dẫn lộ dữ liệu: %s", p)
		}
	}
}

func jobRow(t *testing.T) (status, summary string) {
	t.Helper()
	v := queryStrings(t, `SELECT status::text || '|' || COALESCE(error_summary, '') FROM land_parcel.sync_job`)
	if len(v) != 1 {
		t.Fatalf("muốn một phiên, có %v", v)
	}
	parts := strings.SplitN(v[0], "|", 2)
	return parts[0], parts[1]
}

func TestNormalFullSync(t *testing.T) {
	e := newEnv(t, "normal", "")
	res := e.runFull(t)
	if res.Status != "partial" || res.RecordsRead != 8 || res.RecordsMatched != 6 || res.RecordsError != 2 {
		t.Fatalf("%+v\n%v", res, queryStrings(t, `SELECT error_code::text || ' ' || error_message || ' ' || platform_value::text || ' ' || external_value::text FROM land_parcel.sync_error_queue`))
	}
	if st, _ := jobRow(t); st != "partial" {
		t.Fatal(st)
	}
	// 000005 và 000006 có mã đơn vị cũ tách nhiều nơi: e_addr_unresolved, gắn đúng thửa trên sàn.
	got := queryStrings(t, `SELECT error_code::text || ':' || COALESCE(parcel_id::text, '-') || ':' || locked_parcel::text
		FROM land_parcel.sync_error_queue ORDER BY parcel_id`)
	want := []string{"e_addr_unresolved:" + lpFake.idOf("ILIS-GL-000005") + ":false", "e_addr_unresolved:" + lpFake.idOf("ILIS-GL-000006") + ":false"}
	if joined(got) != joined(want) {
		t.Fatalf("muốn %v, được %v", want, got)
	}
	events := queryStrings(t, `SELECT event_name FROM land_parcel.integration_outbox_event ORDER BY event_name`)
	if joined(events) != "audit.entry_recorded,audit.entry_recorded,"+strings.Repeat("ilis.parcel_snapshot_synced,", 6)+
		"sync.completed,sync.error_queued,sync.error_queued,sync.started" {
		t.Fatal(events)
	}
	if v := queryStrings(t, `SELECT ilis_parcel_id FROM land_parcel.sync_error_queue ORDER BY ilis_parcel_id`); joined(v) != "ILIS-GL-000005,ILIS-GL-000006" {
		t.Fatalf("lỗi phải ghi mã thửa phía iLIS: %v", v)
	}
	// Thửa có lệch không phát ảnh dữ liệu.
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'ilis.parcel_snapshot_synced'
		AND aggregate_id IN ('ILIS-GL-000005', 'ILIS-GL-000006')`); n != 0 {
		t.Fatal(n)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE result_code = 'ok' AND correlated_sync_job_id IS NOT NULL`); n == 0 {
		t.Fatal("nhật ký gọi phải gắn phiên đồng bộ")
	}
	if s := queryStrings(t, `SELECT status::text FROM land_parcel.integration_endpoint WHERE code = 'ilis'`); s[0] != "healthy" {
		t.Fatal(s)
	}
	assertCallLogMasked(t)

	// Chạy lại: lỗi cũ chưa xử lý chỉ tăng số lần gặp, không sinh dòng hay sự kiện mới.
	e.runFull(t)
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE occurrence_count = 2`); n != 2 {
		t.Fatalf("muốn 2 lỗi gặp lại, được %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'sync.error_queued'`); n != 2 {
		t.Fatal(n)
	}
}

func TestDriftScenarios(t *testing.T) {
	cases := []struct {
		scenario, code string
		parcelID       func() string
	}{
		{"drift_owner", "e_mismatch_owner", func() string { return lpFake.idOf("ILIS-GL-000001") }},
		{"drift_area", "e_area_diff", func() string { return lpFake.idOf("ILIS-GL-000001") }},
		// Bỏ mã đơn vị hiện hành, mã cũ 92L02 tách hai nơi: không tự chọn, không tìm được bản sao.
		{"drift_address", "e_addr_unresolved", func() string { return "-" }},
	}
	for _, tc := range cases {
		t.Run(tc.scenario, func(t *testing.T) {
			e := newEnv(t, tc.scenario, "ILIS-GL-000001")
			res := e.runFull(t)
			if res.Status != "partial" {
				t.Fatalf("%+v", res)
			}
			got := queryStrings(t, `SELECT COALESCE(parcel_id::text, '-') FROM land_parcel.sync_error_queue WHERE error_code = $1`, tc.code)
			found := false
			for _, g := range got {
				found = found || g == tc.parcelID()
			}
			if !found {
				t.Fatalf("muốn %s cho %s, được %v", tc.code, tc.parcelID(), got)
			}
			// T2.10b: lỗi gắn thửa trên sàn mang phường xã ở cột admin_unit_code (land_parcel V008) để
			// chính sách hàng lọc phạm vi; platform_value không còn khoá admin_unit_code.
			if tc.parcelID() != "-" {
				if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE error_code = $1
					AND parcel_id = $2::uuid AND admin_unit_code <> '' AND NOT (platform_value ? 'admin_unit_code')`,
					tc.code, tc.parcelID()); n != 1 {
					t.Fatalf("thiếu cột admin_unit_code: %d", n)
				}
			}
			if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'sync.error_queued'
				AND payload->>'error_code' = $1`, tc.code); n == 0 {
				t.Fatal("thiếu sự kiện sync.error_queued")
			}
			assertCallLogMasked(t)
		})
	}
	t.Run("cert_not_found", func(t *testing.T) {
		e := newEnv(t, "cert_not_found", "")
		e.runFull(t)
		got := queryStrings(t, `SELECT parcel_id::text FROM land_parcel.sync_error_queue WHERE error_code = 'e_cert_not_found'`)
		if !strings.Contains(joined(got), lpFake.idOf("ILIS-GL-000001")) {
			t.Fatal(got)
		}
		if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE result_code = 'not_found' AND error_class IS NULL`); n == 0 {
			t.Fatal("404 Giấy chứng nhận là kết quả, không phải lỗi kỹ thuật")
		}
		assertCallLogMasked(t)
	})
}

func TestErrorScenarios(t *testing.T) {
	cases := []struct {
		scenario   string
		summary    string
		errorClass string
		attempts   int
		status     int
	}{
		{"http_500", "transport:", "unavailable", 6, 500},
		{"http_502", "transport:", "unavailable", 6, 502},
		{"http_503", "transport:", "unavailable", 6, 503},
		{"http_504", "transport:", "unavailable", 6, 504},
		{"timeout", "transport:", "timeout", 6, 0},
		{"http_429", "rate_limit:", "rate_limit", 6, 429},
		{"http_401", "auth:", "auth", 1, 401},
		{"http_403", "auth:", "auth", 1, 403},
		{"contract", "contract:", "bad_request", 1, 200},
	}
	for _, tc := range cases {
		t.Run(tc.scenario, func(t *testing.T) {
			e := newEnv(t, tc.scenario, "")
			res := e.runFull(t)
			st, summary := jobRow(t)
			if res.Status != "failed" || st != "failed" || !strings.HasPrefix(summary, tc.summary) {
				t.Fatalf("%s | %s | %+v", st, summary, res)
			}
			rows := queryStrings(t, `SELECT error_class::text || ':' || retry_count || ':' || COALESCE(http_status::text, '-')
				FROM land_parcel.integration_call_log ORDER BY retry_count`)
			if len(rows) != tc.attempts {
				t.Fatalf("muốn %d lần gọi, được %v", tc.attempts, rows)
			}
			for i, r := range rows {
				parts := strings.Split(r, ":")
				if parts[0] != tc.errorClass || parts[1] != strconv.Itoa(i) {
					t.Fatalf("dòng %d: %s", i, r)
				}
			}
			if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue`); n != 0 {
				t.Fatal("lỗi kỹ thuật không vào hàng đợi lỗi đồng bộ")
			}
			if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'sync.failed'`); n != 1 {
				t.Fatal("thiếu sync.failed")
			}
			if tc.scenario == "http_429" {
				for _, d := range e.slept() {
					if d < 300*time.Second {
						t.Fatalf("phải chờ theo Retry-After 300s, chờ %v", d)
					}
				}
			}
			if tc.attempts == 6 && tc.scenario != "http_429" {
				if s := e.slept(); len(s) != 5 || s[0] < 30*time.Second || s[4] < 2*time.Hour {
					t.Fatalf("lịch lùi sai: %v", s)
				}
			}
			if tc.attempts == 1 && len(e.slept()) != 0 {
				t.Fatal("lỗi xác thực và lệch hợp đồng không thử lại")
			}
			assertCallLogMasked(t)
		})
	}
}

func TestFlakyRecoversWithSameRequestID(t *testing.T) {
	e := newEnv(t, "flaky", "")
	res := e.runFull(t)
	if res.Status != "partial" || res.RecordsRead != 8 {
		t.Fatalf("%+v", res)
	}
	// Mỗi lời gọi lỗi 503 hai lần rồi thành công ở lần thử thứ ba với cùng X-Request-Id.
	if n := queryInt(t, `SELECT count(DISTINCT request_id) FROM land_parcel.integration_call_log WHERE http_status = 503
		AND request_id NOT IN (SELECT request_id FROM land_parcel.integration_call_log WHERE result_code = 'ok' AND retry_count = 2)`); n != 0 {
		t.Fatalf("%d lời gọi không hồi phục", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE result_code = 'ok' AND retry_count = 2`); n == 0 {
		t.Fatal("không thấy lần thử thứ ba thành công")
	}
}

// Phiên running treo sau khi service dừng giữa chừng được chuyển failed kèm sync.failed, rồi
// vòng worker nhận được phiên mới.
func TestRecoverStaleThenWorkerRuns(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	const staleID = "0193b8a4-7c1e-7d2a-9f3b-0000000000aa"
	if _, err := adminPool.Exec(ctx, `INSERT INTO land_parcel.sync_job (id, endpoint_code, job_type, trigger_kind, status, started_at)
		VALUES ($1, 'ilis', 'ilis_full', 'schedule', 'running', now() - interval '3 hours')`, staleID); err != nil {
		t.Fatal(err)
	}
	if _, err := e.syncer.Enqueue(ctx, syncer.JobDelta, syncer.TriggerSched); err != nil {
		t.Fatal(err)
	}
	if ran, _, err := e.syncer.RunNext(ctx); ran || err != nil {
		t.Fatal("còn phiên running thì không nhận phiên mới")
	}
	e.syncer.StaleAfter = time.Hour
	wctx, cancel := context.WithCancel(ctx)
	done := make(chan struct{})
	go func() { e.syncer.Work(wctx, 50*time.Millisecond); close(done) }()
	deadline := time.Now().Add(30 * time.Second)
	for time.Now().Before(deadline) && queryInt(t, `SELECT count(*) FROM land_parcel.sync_job WHERE status IN ('queued', 'running')`) > 0 {
		time.Sleep(100 * time.Millisecond)
	}
	cancel()
	<-done
	got := queryStrings(t, `SELECT job_type::text || '/' || status::text || '/' || COALESCE(error_summary, '') FROM land_parcel.sync_job ORDER BY created_at`)
	if len(got) != 2 || !strings.HasPrefix(got[0], "ilis_full/failed/interrupted:") || got[1] != "ilis_delta/partial/" {
		t.Fatal(got)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'sync.failed'
		AND aggregate_id = $1`, staleID); n != 1 {
		t.Fatal(n)
	}
}
