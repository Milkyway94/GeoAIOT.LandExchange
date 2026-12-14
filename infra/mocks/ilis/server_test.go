package main

import (
	"context"
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

func newTestServer(t *testing.T, mutate func(*Config)) *httptest.Server {
	t.Helper()
	store, err := LoadStore(true)
	if err != nil {
		t.Fatalf("LoadStore: %v", err)
	}
	cfg := Config{
		DefaultScenario: ScenarioNormal, TimeoutDelay: 2 * time.Second,
		SlowDelay: 50 * time.Millisecond, FlakyFailCount: 2, WritebackEnabled: true,
	}
	if mutate != nil {
		mutate(&cfg)
	}
	ts := httptest.NewServer(NewServer(cfg, store, slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(ts.Close)
	return ts
}

func do(t *testing.T, ts *httptest.Server, method, path string, headers map[string]string, body string) (*http.Response, []byte) {
	t.Helper()
	req, err := http.NewRequest(method, ts.URL+path, strings.NewReader(body))
	if err != nil {
		t.Fatal(err)
	}
	for k, v := range headers {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	b, _ := io.ReadAll(resp.Body)
	return resp, b
}

func decodeParcel(t *testing.T, b []byte) Parcel {
	t.Helper()
	var p Parcel
	if err := json.Unmarshal(b, &p); err != nil {
		t.Fatalf("giải mã thửa đất: %v; %s", err, b)
	}
	return p
}

func TestFixtureIsSimulatedAndHasNoDistrict(t *testing.T) {
	for _, raw := range [][]byte{parcelsJSON, adminUnitsJSON} {
		low := strings.ToLower(string(raw))
		for _, banned := range []string{"district", "quận", "huyện"} {
			if strings.Contains(low, banned) {
				t.Errorf("dữ liệu giả lập chứa %q (ràng buộc 1: không có cấp huyện)", banned)
			}
		}
		if !strings.Contains(string(raw), "GIẢ LẬP") {
			t.Error("tệp dữ liệu phải ghi rõ GIẢ LẬP")
		}
	}
	store, _ := LoadStore(true)
	unresolved, legacy := 0, 0
	for _, p := range store.All() {
		if !p.Simulated {
			t.Errorf("%s thiếu is_simulated", p.IlisParcelID)
		}
		if p.LegacyAdminUnitCode != nil {
			legacy++
			if p.AdminUnitCode == nil {
				unresolved++
				if n := len(store.NewUnitsOf(*p.LegacyAdminUnitCode)); n < 2 {
					t.Errorf("%s không có phường mới nhưng đơn vị cũ chỉ tách vào %d đơn vị", p.IlisParcelID, n)
				}
			}
		}
	}
	if legacy < 3 || unresolved < 2 {
		t.Errorf("cần đủ thửa địa chỉ cũ: legacy=%d unresolved=%d", legacy, unresolved)
	}
}

func TestHealthz(t *testing.T) {
	ts := newTestServer(t, func(c *Config) { c.DefaultScenario = ScenarioHTTP500; c.Token = "x" })
	resp, _ := do(t, ts, "GET", "/healthz", nil, "")
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("healthz phải 200 bất kể kịch bản, được %d", resp.StatusCode)
	}
}

func TestGetParcelNormal(t *testing.T) {
	ts := newTestServer(t, nil)
	resp, b := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", nil, "")
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("status %d", resp.StatusCode)
	}
	p := decodeParcel(t, b)
	if p.AdminUnitCode == nil || *p.AdminUnitCode != "92TA" || p.Certificate == nil || len(p.LandUsers) == 0 {
		t.Fatalf("bản ghi thiếu trường: %s", b)
	}
	if strings.Contains(string(b), "\"drift\"") {
		t.Fatal("khối drift nội bộ không được trả ra API")
	}
	if resp.Header.Get("X-Mock-Simulated") != "true" {
		t.Fatal("thiếu header X-Mock-Simulated")
	}
}

func TestNotFound(t *testing.T) {
	ts := newTestServer(t, nil)
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels/KHONG-CO", nil, "")
	if resp.StatusCode != http.StatusNotFound {
		t.Fatalf("status %d", resp.StatusCode)
	}
}

func TestListPaginationCoversAll(t *testing.T) {
	ts := newTestServer(t, nil)
	seen := map[string]bool{}
	path := "/ilis/v1/parcels?page_size=3"
	for range 10 {
		resp, b := do(t, ts, "GET", path, nil, "")
		if resp.StatusCode != http.StatusOK {
			t.Fatalf("status %d: %s", resp.StatusCode, b)
		}
		var pg page
		if err := json.Unmarshal(b, &pg); err != nil {
			t.Fatal(err)
		}
		for _, p := range pg.Items {
			if seen[p.IlisParcelID] {
				t.Fatalf("trùng %s giữa các trang", p.IlisParcelID)
			}
			seen[p.IlisParcelID] = true
		}
		if pg.NextPageToken == nil {
			break
		}
		path = "/ilis/v1/parcels?page_size=3&page_token=" + *pg.NextPageToken
	}
	store, _ := LoadStore(true)
	if len(seen) != len(store.All()) {
		t.Fatalf("phân trang trả %d, bộ dữ liệu có %d", len(seen), len(store.All()))
	}
}

func TestListFilterAndBadPaging(t *testing.T) {
	ts := newTestServer(t, nil)
	_, b := do(t, ts, "GET", "/ilis/v1/parcels?admin_unit_code=92CR", nil, "")
	var pg page
	_ = json.Unmarshal(b, &pg)
	if len(pg.Items) != 2 {
		t.Fatalf("92CR phải có 2 thửa, được %d", len(pg.Items))
	}
	for _, q := range []string{"page_size=0", "page_size=501", "page_token=!!"} {
		resp, _ := do(t, ts, "GET", "/ilis/v1/parcels?"+q, nil, "")
		if resp.StatusCode != http.StatusBadRequest {
			t.Errorf("%s: status %d", q, resp.StatusCode)
		}
	}
}

func TestChangesSince(t *testing.T) {
	ts := newTestServer(t, nil)
	_, b := do(t, ts, "GET", "/ilis/v1/parcels/changes?since=2026-12-02T00:00:00%2B07:00", nil, "")
	var pg page
	if err := json.Unmarshal(b, &pg); err != nil {
		t.Fatal(err)
	}
	if len(pg.Items) != 4 {
		t.Fatalf("phải có 4 thửa thay đổi sau 02/12, được %d", len(pg.Items))
	}
	if pg.NextCursor == nil || !strings.HasPrefix(*pg.NextCursor, "2026-12-06T08:00:00") {
		t.Fatalf("next_cursor sai: %v", pg.NextCursor)
	}
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels/changes?since=hom-qua", nil, "")
	if resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("since sai phải 400, được %d", resp.StatusCode)
	}
}

func TestByLocationAndCertificate(t *testing.T) {
	ts := newTestServer(t, nil)
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels/by-location?admin_unit_code=92TA&map_sheet_no=25&parcel_no=148", nil, "")
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("by-location %d", resp.StatusCode)
	}
	resp, _ = do(t, ts, "GET", "/ilis/v1/parcels/by-location?admin_unit_code=92TA", nil, "")
	if resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("thiếu tham số phải 400, được %d", resp.StatusCode)
	}
	resp, _ = do(t, ts, "GET", "/ilis/v1/certificates/GL%20000101", nil, "")
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("certificate %d", resp.StatusCode)
	}
	resp, _ = do(t, ts, "GET", "/ilis/v1/certificates/GL%20000101", map[string]string{HeaderScenario: ScenarioCertNotFound}, "")
	if resp.StatusCode != http.StatusNotFound || resp.Header.Get("X-Mock-Error-Class") != "data_conflict" {
		t.Fatalf("cert_not_found: %d %q", resp.StatusCode, resp.Header.Get("X-Mock-Error-Class"))
	}
}

func TestTransportAndAuthScenarios(t *testing.T) {
	cases := []struct {
		scenario string
		status   int
		class    string
	}{
		{ScenarioHTTP500, 500, "transport"},
		{ScenarioHTTP502, 502, "transport"},
		{ScenarioHTTP503, 503, "transport"},
		{ScenarioHTTP504, 504, "transport"},
		{ScenarioHTTP429, 429, "rate_limit"},
		{ScenarioHTTP401, 401, "auth"},
		{ScenarioHTTP403, 403, "auth"},
	}
	ts := newTestServer(t, nil)
	for _, c := range cases {
		t.Run(c.scenario, func(t *testing.T) {
			resp, b := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", map[string]string{HeaderScenario: c.scenario}, "")
			if resp.StatusCode != c.status || resp.Header.Get("X-Mock-Error-Class") != c.class {
				t.Fatalf("được %d %q", resp.StatusCode, resp.Header.Get("X-Mock-Error-Class"))
			}
			var e map[string]apiError
			if err := json.Unmarshal(b, &e); err != nil || e["error"].Code == "" || !e["error"].Simulated {
				t.Fatalf("thân lỗi sai: %s", b)
			}
			if c.status == 429 && resp.Header.Get("Retry-After") != "300" {
				t.Fatal("429 phải có Retry-After 300")
			}
		})
	}
}

func TestDefaultScenarioFromConfig(t *testing.T) {
	ts := newTestServer(t, func(c *Config) { c.DefaultScenario = ScenarioHTTP503 })
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels", nil, "")
	if resp.StatusCode != 503 {
		t.Fatalf("kịch bản mặc định không áp: %d", resp.StatusCode)
	}
	resp, _ = do(t, ts, "GET", "/ilis/v1/parcels", map[string]string{HeaderScenario: ScenarioNormal}, "")
	if resp.StatusCode != 200 {
		t.Fatalf("header phải ghi đè cấu hình: %d", resp.StatusCode)
	}
}

func TestUnknownScenario(t *testing.T) {
	ts := newTestServer(t, nil)
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels", map[string]string{HeaderScenario: "khong_co"}, "")
	if resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("status %d", resp.StatusCode)
	}
}

func TestTimeoutRespectsClientDeadline(t *testing.T) {
	ts := newTestServer(t, func(c *Config) { c.TimeoutDelay = 5 * time.Second })
	ctx, cancel := context.WithTimeout(context.Background(), 200*time.Millisecond)
	defer cancel()
	req, _ := http.NewRequestWithContext(ctx, "GET", ts.URL+"/ilis/v1/parcels", nil)
	req.Header.Set(HeaderScenario, ScenarioTimeout)
	start := time.Now()
	_, err := http.DefaultClient.Do(req)
	if err == nil {
		t.Fatal("phải hết thời hạn phía client")
	}
	if time.Since(start) > 2*time.Second {
		t.Fatal("client không bị giữ quá thời hạn của nó")
	}
}

func TestTimeoutReturns504AfterDelay(t *testing.T) {
	ts := newTestServer(t, func(c *Config) { c.TimeoutDelay = 50 * time.Millisecond })
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels", map[string]string{HeaderScenario: ScenarioTimeout}, "")
	if resp.StatusCode != http.StatusGatewayTimeout {
		t.Fatalf("status %d", resp.StatusCode)
	}
}

func TestSlowStillServes(t *testing.T) {
	ts := newTestServer(t, nil)
	start := time.Now()
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", map[string]string{HeaderScenario: ScenarioSlow}, "")
	if resp.StatusCode != 200 || time.Since(start) < 50*time.Millisecond {
		t.Fatalf("slow: %d sau %v", resp.StatusCode, time.Since(start))
	}
}

func TestFlakyFailsThenSucceeds(t *testing.T) {
	ts := newTestServer(t, nil)
	h := map[string]string{HeaderScenario: ScenarioFlaky, HeaderRequestID: "req-1", HeaderFailCount: "2"}
	var got []int
	for range 3 {
		resp, _ := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", h, "")
		got = append(got, resp.StatusCode)
	}
	if got[0] != 503 || got[1] != 503 || got[2] != 200 {
		t.Fatalf("flaky phải 503,503,200; được %v", got)
	}
}

func TestContractScenarioBreaksSchema(t *testing.T) {
	ts := newTestServer(t, nil)
	resp, b := do(t, ts, "GET", "/ilis/v1/parcels", map[string]string{HeaderScenario: ScenarioContract}, "")
	if resp.StatusCode != 200 || resp.Header.Get("X-Mock-Error-Class") != "contract" {
		t.Fatalf("contract: %d", resp.StatusCode)
	}
	var pg page
	if err := json.Unmarshal(b, &pg); err == nil {
		t.Fatal("thân trả về phải sai lược đồ để adapter phân loại contract")
	}
}

func TestDriftOwner(t *testing.T) {
	ts := newTestServer(t, nil)
	_, b := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", map[string]string{HeaderScenario: ScenarioDriftOwner}, "")
	p := decodeParcel(t, b)
	if p.LandUsers[0].FullName != "Nguyễn Văn Á (giả lập)" {
		t.Fatalf("tên chủ phải lệch, được %q", p.LandUsers[0].FullName)
	}
	_, b = do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", nil, "")
	if decodeParcel(t, b).LandUsers[0].FullName != "Nguyễn Văn A (giả lập)" {
		t.Fatal("kịch bản lệch không được sửa bộ dữ liệu gốc")
	}
}

func TestDriftAreaExceedsThreshold(t *testing.T) {
	ts := newTestServer(t, nil)
	_, b := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", map[string]string{HeaderScenario: ScenarioDriftArea}, "")
	p := decodeParcel(t, b)
	diff := (p.AreaM2 - p.Certificate.AreaM2) / p.Certificate.AreaM2
	if diff <= 0.005 {
		t.Fatalf("lệch diện tích %.4f phải vượt 0,5%%", diff)
	}
}

func TestDriftAddressGivesAmbiguousLegacy(t *testing.T) {
	ts := newTestServer(t, nil)
	_, b := do(t, ts, "GET", "/ilis/v1/parcels/ILIS-GL-000001", map[string]string{HeaderScenario: ScenarioDriftAddress}, "")
	p := decodeParcel(t, b)
	if p.AdminUnitCode != nil || p.LegacyAdminUnitCode == nil {
		t.Fatalf("drift_address phải bỏ phường hiện hành, giữ đơn vị cũ: %s", b)
	}
	store, _ := LoadStore(true)
	if len(store.NewUnitsOf(*p.LegacyAdminUnitCode)) < 2 {
		t.Fatal("đơn vị cũ phải tách vào từ hai đơn vị mới trở lên")
	}
}

func TestDriftTargetOnlyOneParcel(t *testing.T) {
	ts := newTestServer(t, nil)
	h := map[string]string{HeaderScenario: ScenarioDriftArea, HeaderTarget: "ILIS-GL-000002"}
	_, b := do(t, ts, "GET", "/ilis/v1/parcels", h, "")
	var pg page
	_ = json.Unmarshal(b, &pg)
	for _, p := range pg.Items {
		changed := p.Certificate != nil && p.AreaM2 != p.Certificate.AreaM2
		if changed != (p.IlisParcelID == "ILIS-GL-000002") {
			t.Errorf("%s: changed=%v", p.IlisParcelID, changed)
		}
	}
}

func TestAuthToken(t *testing.T) {
	ts := newTestServer(t, func(c *Config) { c.Token = "dev-token" })
	resp, _ := do(t, ts, "GET", "/ilis/v1/parcels", nil, "")
	if resp.StatusCode != 401 {
		t.Fatalf("không token phải 401, được %d", resp.StatusCode)
	}
	resp, _ = do(t, ts, "GET", "/ilis/v1/parcels", map[string]string{"Authorization": "Bearer dev-token"}, "")
	if resp.StatusCode != 200 {
		t.Fatalf("đúng token phải 200, được %d", resp.StatusCode)
	}
}

func TestRegistration(t *testing.T) {
	ok := `{"ilis_parcel_id":"ILIS-GL-000001","case_code":"CT-TA-025-001","new_certificate_no":"GL 900001","registered_at":"2026-12-10T09:00:00+07:00"}`
	ts := newTestServer(t, nil)
	cases := []struct {
		body   string
		status int
	}{
		{ok, 202},
		{`{"ilis_parcel_id":"ILIS-GL-000001"}`, 400},
		{`{"x":1}`, 400},
		{strings.Replace(ok, "ILIS-GL-000001", "KHONG-CO", 1), 404},
		{strings.Replace(ok, "2026-12-10T09:00:00+07:00", "10/12/2026", 1), 400},
	}
	for _, c := range cases {
		resp, b := do(t, ts, "POST", "/ilis/v1/registrations", map[string]string{"Content-Type": "application/json"}, c.body)
		if resp.StatusCode != c.status {
			t.Errorf("%s: được %d, cần %d (%s)", c.body, resp.StatusCode, c.status, b)
		}
	}
	off := newTestServer(t, func(c *Config) { c.WritebackEnabled = false })
	resp, _ := do(t, off, "POST", "/ilis/v1/registrations", nil, ok)
	if resp.StatusCode != 403 {
		t.Fatalf("tắt ghi trả phải 403, được %d", resp.StatusCode)
	}
}
