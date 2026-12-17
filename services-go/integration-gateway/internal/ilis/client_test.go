package ilis

import (
	"context"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

const parcelJSON = `{"ilis_parcel_id":"ILIS-GL-000001","map_sheet_no":"25","parcel_no":"148",
"admin_unit_code":"92TA","address_text":"Số 15 (giả lập)","legacy_address_text":null,
"legacy_admin_unit_code":null,"land_type_code":"ODT","area_m2":120.5,"term_type":"indefinite",
"term_end_date":null,"source_updated_at":"2026-11-20T08:15:00+07:00","srid":4326,
"certificate":{"ilis_certificate_id":"ILIS-GCN-1","certificate_no":"GL 000101","issued_date":"2025-09-12",
"issued_by":"VPĐK","status":"issued","area_m2":120.5,"term_type":"indefinite","term_end_date":null},
"land_users":[{"owner_kind":"citizen","full_name":"Nguyễn Văn A (giả lập)","national_id":"999000000001",
"national_id_masked":"9990•••••001","share_ratio":null,"is_primary":true}],"restrictions":[]}`

type recObserver struct {
	mu   sync.Mutex
	recs []CallRecord
}

func (o *recObserver) ObserveCall(_ context.Context, r CallRecord) {
	o.mu.Lock()
	defer o.mu.Unlock()
	o.recs = append(o.recs, r)
}

func (o *recObserver) all() []CallRecord {
	o.mu.Lock()
	defer o.mu.Unlock()
	return append([]CallRecord(nil), o.recs...)
}

func newTestClient(t *testing.T, h http.HandlerFunc, threshold int) (*Client, *recObserver, *Breaker) {
	t.Helper()
	srv := httptest.NewServer(h)
	t.Cleanup(srv.Close)
	obs := &recObserver{}
	br := NewBreaker(threshold, time.Hour, nil, nil)
	c, err := NewClient(Options{
		BaseURL: srv.URL, BearerToken: "tok", Timeout: 2 * time.Second, RatePerSec: 1000, RateBurst: 1000,
		Policy: Policy{
			TransportBackoff: []time.Duration{time.Millisecond, time.Millisecond, time.Millisecond, time.Millisecond, time.Millisecond},
			RateLimitBackoff: []time.Duration{time.Millisecond, time.Millisecond, time.Millisecond, time.Millisecond, time.Millisecond},
			JitterPercent:    20,
		},
		Breaker: br, Observer: obs,
		Sleep: func(ctx context.Context, _ time.Duration) error { return ctx.Err() },
	})
	if err != nil {
		t.Fatal(err)
	}
	return c, obs, br
}

func TestGetParcelOK(t *testing.T) {
	c, obs, _ := newTestClient(t, func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("Authorization") != "Bearer tok" || r.Header.Get("X-Request-Id") == "" {
			w.WriteHeader(401)
			return
		}
		_, _ = w.Write([]byte(parcelJSON))
	}, 5)
	p, err := c.GetParcel(context.Background(), "ILIS-GL-000001")
	if err != nil {
		t.Fatal(err)
	}
	if p.AreaCentiM2 != 12050 || p.Certificate.CertificateNo != "GL 000101" || p.LandUsers[0].NationalID != "999000000001" {
		t.Fatalf("giải mã sai: %+v", p)
	}
	// Dạng che dựng lại từ national_id theo mẫu che chung (docs/09 mục 9.4).
	if p.LandUsers[0].NationalIDMasked != "9990•••••001" {
		t.Fatalf("dạng che phải theo mẫu chung, được %q", p.LandUsers[0].NationalIDMasked)
	}
	recs := obs.all()
	if len(recs) != 1 || recs[0].ResultCode != "ok" || recs[0].ErrorClass != "" || recs[0].RecordCount != 1 {
		t.Fatalf("nhật ký sai: %+v", recs)
	}
}

func TestRetryClasses(t *testing.T) {
	cases := []struct {
		name      string
		status    int
		header    map[string]string
		wantClass Class
		wantCalls int
		wantErrCl string
	}{
		{"500 thử lại 5 lần", 500, nil, ClassTransport, 6, "unavailable"},
		{"502", 502, nil, ClassTransport, 6, "unavailable"},
		{"503", 503, nil, ClassTransport, 6, "unavailable"},
		{"504", 504, nil, ClassTransport, 6, "unavailable"},
		{"429 thử lại theo Retry-After", 429, map[string]string{"Retry-After": "300"}, ClassRateLimit, 6, "rate_limit"},
		{"401 không thử lại", 401, nil, ClassAuth, 1, "auth"},
		{"403 không thử lại", 403, nil, ClassAuth, 1, "auth"},
		{"400 là lệch hợp đồng", 400, nil, ClassContract, 1, "bad_request"},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var calls atomic.Int32
			c, obs, _ := newTestClient(t, func(w http.ResponseWriter, _ *http.Request) {
				calls.Add(1)
				for k, v := range tc.header {
					w.Header().Set(k, v)
				}
				w.WriteHeader(tc.status)
			}, 100)
			_, err := c.GetParcel(context.Background(), "X")
			e, ok := AsError(err)
			if !ok || e.Class != tc.wantClass {
				t.Fatalf("lỗi %v, muốn nhóm %s", err, tc.wantClass)
			}
			if int(calls.Load()) != tc.wantCalls || e.Attempts != tc.wantCalls {
				t.Fatalf("số lần gọi %d (attempts %d), muốn %d", calls.Load(), e.Attempts, tc.wantCalls)
			}
			recs := obs.all()
			for i, r := range recs {
				if r.RetryCount != i || r.ErrorClass != tc.wantErrCl {
					t.Fatalf("dòng nhật ký %d sai: %+v", i, r)
				}
			}
			if tc.status == 429 && e.RetryAfter != 300*time.Second {
				t.Fatalf("Retry-After %v", e.RetryAfter)
			}
		})
	}
}

func TestFlakyRecovers(t *testing.T) {
	seen := map[string]int{}
	var mu sync.Mutex
	c, obs, _ := newTestClient(t, func(w http.ResponseWriter, r *http.Request) {
		mu.Lock()
		seen[r.Header.Get("X-Request-Id")]++
		n := seen[r.Header.Get("X-Request-Id")]
		mu.Unlock()
		if n <= 2 {
			w.WriteHeader(503)
			return
		}
		_, _ = w.Write([]byte(parcelJSON))
	}, 5)
	if _, err := c.GetParcel(context.Background(), "ILIS-GL-000001"); err != nil {
		t.Fatal(err)
	}
	if len(seen) != 1 {
		t.Fatalf("mọi lần thử phải cùng X-Request-Id, được %d mã", len(seen))
	}
	if recs := obs.all(); len(recs) != 3 || recs[2].ResultCode != "ok" {
		t.Fatalf("nhật ký %+v", recs)
	}
}

func TestContractScenario(t *testing.T) {
	c, obs, _ := newTestClient(t, func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("X-Ilis-Schema-Version", "999")
		_, _ = w.Write([]byte(`{"items":[{"ilis_parcel_id":12345,"area_m2":"không phải số"}],"next_page_token":7}`))
	}, 5)
	_, err := c.ListParcels(context.Background(), 10, "")
	if ClassOf(err) != ClassContract {
		t.Fatalf("muốn contract, được %v", err)
	}
	if recs := obs.all(); len(recs) != 1 || recs[0].ErrorClass != "bad_request" {
		t.Fatalf("nhật ký %+v", recs)
	}
}

func TestSchemaErrorsWithoutVersionHeader(t *testing.T) {
	bodies := []string{
		`{"items":[{"ilis_parcel_id":12345}]}`,
		`{"items":[{"ilis_parcel_id":"A","map_sheet_no":"1","parcel_no":"2","land_type_code":"ODT","area_m2":"x","term_type":"indefinite","source_updated_at":"2026-01-01T00:00:00Z"}]}`,
		`{"items":[{"ilis_parcel_id":"A","map_sheet_no":"1","parcel_no":"2","land_type_code":"ODT","area_m2":10,"term_type":"vĩnh viễn","source_updated_at":"2026-01-01T00:00:00Z"}]}`,
		`{"items":[{"ilis_parcel_id":"A","map_sheet_no":"1","parcel_no":"2","land_type_code":"ODT","area_m2":10,"term_type":"indefinite"}]}`,
		`{"next_page_token":null}`,
	}
	for i, b := range bodies {
		c, _, _ := newTestClient(t, func(w http.ResponseWriter, _ *http.Request) { _, _ = w.Write([]byte(b)) }, 5)
		if _, err := c.ListParcels(context.Background(), 10, ""); ClassOf(err) != ClassContract {
			t.Fatalf("thân %d: muốn contract, được %v", i, err)
		}
	}
}

func TestCertificatePathEscapedOnce(t *testing.T) {
	var got string
	c, _, _ := newTestClient(t, func(w http.ResponseWriter, r *http.Request) {
		got = r.URL.EscapedPath()
		_, _ = w.Write([]byte(`{"ilis_parcel_id":"ILIS-GL-000001","certificate":{"certificate_no":"GL 000101","status":"issued","area_m2":120.5,"term_type":"indefinite"}}`))
	}, 5)
	if _, err := c.GetCertificate(context.Background(), "GL 000101"); err != nil {
		t.Fatal(err)
	}
	if got != "/ilis/v1/certificates/GL%20000101" {
		t.Fatalf("đường dẫn thoát sai: %s", got)
	}
}

func TestNotFoundAndCertificateMasked(t *testing.T) {
	c, obs, _ := newTestClient(t, func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(404) }, 5)
	_, err := c.GetCertificate(context.Background(), "GL 000101")
	if !IsNotFound(err) {
		t.Fatalf("muốn not_found, được %v", err)
	}
	r := obs.all()[0]
	if strings.Contains(r.PathMasked, "000101") || r.PathMasked != "/ilis/v1/certificates/{certificate_no}" {
		t.Fatalf("đường dẫn chưa che: %q", r.PathMasked)
	}
	if r.ResultCode != "not_found" || r.ErrorClass != "" {
		t.Fatalf("%+v", r)
	}
}

func TestCircuitOpensAndFailsFast(t *testing.T) {
	var calls atomic.Int32
	c, obs, br := newTestClient(t, func(w http.ResponseWriter, _ *http.Request) {
		calls.Add(1)
		w.WriteHeader(500)
	}, 1)
	_, _ = c.GetParcel(context.Background(), "X")
	if st, _ := br.State(); st != CircuitOpen {
		t.Fatalf("bộ ngắt mạch phải mở, đang %s", st)
	}
	before := calls.Load()
	_, err := c.GetParcel(context.Background(), "X")
	e, _ := AsError(err)
	if e == nil || !e.CircuitOpen || calls.Load() != before {
		t.Fatalf("phải chặn ngay khi mạch mở: %v", err)
	}
	recs := obs.all()
	if last := recs[len(recs)-1]; last.ResultCode != "circuit_open" || last.ErrorClass != "unavailable" {
		t.Fatalf("%+v", last)
	}
}

func TestDeadlineStopsRetries(t *testing.T) {
	var calls atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		calls.Add(1)
		w.WriteHeader(503)
	}))
	defer srv.Close()
	c, err := NewClient(Options{BaseURL: srv.URL, Timeout: time.Second, RatePerSec: 100, RateBurst: 100,
		Policy:  Policy{TransportBackoff: []time.Duration{30 * time.Second}},
		Breaker: NewBreaker(5, time.Minute, nil, nil), Observer: &recObserver{}})
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	start := time.Now()
	_, err = c.GetParcel(ctx, "X")
	if ClassOf(err) != ClassTransport || calls.Load() != 1 || time.Since(start) > time.Second {
		t.Fatalf("không được chờ 30s khi thời hạn bên gọi chỉ 2s: %v, %d lần", err, calls.Load())
	}
}

func TestTimeoutIsTransport(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		select {
		case <-r.Context().Done():
		case <-time.After(2 * time.Second):
		}
	}))
	defer srv.Close()
	obs := &recObserver{}
	c, _ := NewClient(Options{BaseURL: srv.URL, Timeout: 50 * time.Millisecond, RatePerSec: 100, RateBurst: 100,
		Breaker: NewBreaker(5, time.Minute, nil, nil), Observer: obs})
	_, err := c.GetParcel(context.Background(), "X")
	if ClassOf(err) != ClassTransport {
		t.Fatal(err)
	}
	if r := obs.all()[0]; r.ResultCode != "timeout" || r.ErrorClass != "timeout" || r.HTTPStatus != 0 {
		t.Fatalf("%+v", r)
	}
}

func TestMaskPath(t *testing.T) {
	got := MaskPath("/ilis/v1/parcels/by-location", url.Values{"admin_unit_code": {"92TA"}, "map_sheet_no": {"25"}, "parcel_no": {"148"}})
	if got != "/ilis/v1/parcels/by-location?admin_unit_code=92TA&map_sheet_no=•&parcel_no=•" {
		t.Fatal(got)
	}
	if got := MaskPath("/x/{id}", url.Values{"since": {"999000000001"}}); strings.Contains(got, "999000000001") {
		t.Fatalf("số định danh lọt qua: %s", got)
	}
}

func TestBreakerHalfOpen(t *testing.T) {
	now := time.Unix(0, 0)
	var states []CircuitState
	b := NewBreaker(2, time.Minute, func() time.Time { return now }, func(s CircuitState) { states = append(states, s) })
	b.Failure()
	if !b.Allow() {
		t.Fatal("chưa tới ngưỡng")
	}
	b.Failure()
	if b.Allow() {
		t.Fatal("đã mở")
	}
	now = now.Add(2 * time.Minute)
	if !b.Allow() || b.Allow() {
		t.Fatal("nửa mở chỉ cho một lời gọi thăm dò")
	}
	b.Success()
	if st, _ := b.State(); st != CircuitClosed {
		t.Fatal(st)
	}
	want := []CircuitState{CircuitOpen, CircuitHalfOpen, CircuitClosed}
	if len(states) != 3 || states[0] != want[0] || states[1] != want[1] || states[2] != want[2] {
		t.Fatalf("%v", states)
	}
}

func TestParseFormatCenti(t *testing.T) {
	for in, want := range map[string]int64{"120.5": 12050, "86": 8600, "1820.75": 182075} {
		got, err := ParseCenti(in)
		if err != nil || got != want {
			t.Fatalf("%s: %d %v", in, got, err)
		}
	}
	if _, err := ParseCenti("1.234"); err == nil {
		t.Fatal("ba chữ số thập phân phải lỗi")
	}
	if FormatCenti(12540) != "125.40" {
		t.Fatal(FormatCenti(12540))
	}
}

// national_id_masked do iLIS gửi không bao giờ được chuyển tiếp: iLIS che kiểu khác thì vẫn dựng lại theo
// mẫu chung từ national_id; không có national_id thì rỗng (task T4.11).
func TestLandUserIgnoresIlisMask(t *testing.T) {
	for _, c := range []struct{ id, ilisMask, want string }{
		{"999000000001", "999******001", "9990•••••001"},
		{"999000000001", "khác hẳn", "9990•••••001"},
		{"", "999******001", ""},
	} {
		u, err := wireLandUser{OwnerKind: "citizen", FullName: "Nguyễn Văn A (giả lập)", NationalID: c.id,
			NationalIDMasked: c.ilisMask}.toLandUser()
		if err != nil {
			t.Fatal(err)
		}
		if u.NationalIDMasked != c.want {
			t.Fatalf("%q/%q: được %q, muốn %q", c.id, c.ilisMask, u.NationalIDMasked, c.want)
		}
	}
}

// previous_certificates (giả lập, docs/05 mục 5.2, task T4.C1): giấy cũ vào PreviousCertificates; số giấy thay chỉ
// lấy từ replaced_by_certificate_no khi iLIS báo và status = replaced, không đoán từ giấy hiện hành.
func TestDecodePreviousCertificates(t *testing.T) {
	raw := strings.Replace(parcelJSON, `"restrictions":[]}`, `"restrictions":[],"previous_certificates":[
{"certificate_no":"GL 000050","status":"replaced","issued_date":"2015-01-02"},
{"certificate_no":"GL 000040","status":"replaced","replaced_by_certificate_no":"GL 000050"},
{"certificate_no":"GL 000030","status":"revoked","replaced_by_certificate_no":"GL 000040"},
{"certificate_no":"GL 000101","status":"issued"}]}`, 1)
	p, err := decodeParcel([]byte(raw))
	if err != nil {
		t.Fatal(err)
	}
	if len(p.PreviousCertificates) != 3 {
		t.Fatalf("ba giấy cũ (bỏ bản trùng giấy hiện hành): %+v", p.PreviousCertificates)
	}
	if p.PreviousCertificates[0].ReplacedByCertificateNo != "" || p.PreviousCertificates[1].ReplacedByCertificateNo != "GL 000050" ||
		p.PreviousCertificates[2].ReplacedByCertificateNo != "" {
		t.Fatalf("replaced_by_certificate_no: %+v", p.PreviousCertificates)
	}
	bad := strings.Replace(parcelJSON, `"restrictions":[]}`, `"restrictions":[],"previous_certificates":[{"certificate_no":"","status":"replaced"}]}`, 1)
	if _, err := decodeParcel([]byte(bad)); !IsSchemaError(err) {
		t.Fatalf("giấy cũ thiếu số là sai lược đồ: %v", err)
	}
}
