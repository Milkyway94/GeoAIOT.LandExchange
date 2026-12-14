package verify

import (
	"context"
	"encoding/json"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/http/httptest"
	"sort"
	"strings"
	"sync"
	"testing"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

type nopStore struct{}

// noCodes là bảng verification_code rỗng: không mã nào tra được.
type noCodes struct{}

func (noCodes) RecordForVerificationCode(context.Context, string) (store.RecordKey, bool, error) {
	return store.RecordKey{}, false, nil
}

func (nopStore) RecordStatuses(context.Context, []store.RecordKey) ([]store.RecordStatus, error) {
	return nil, nil
}
func (nopStore) CategoryForRecord(context.Context, ledger.RecordType, string) (*string, error) {
	return nil, nil
}
func (nopStore) BatchOf(context.Context, store.Anchor) (ledger.Batch, error) {
	return ledger.Batch{}, nil
}

type sink struct {
	mu  sync.Mutex
	evs []store.Outbox
}

func (s *sink) InsertOutbox(_ context.Context, evs ...store.Outbox) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.evs = append(s.evs, evs...)
	return nil
}

func newHandler(alerts *sink) (*Handler, *[]time.Duration) {
	var slept []time.Duration
	h := &Handler{Service: &Service{Resolver: TableResolver{Codes: noCodes{}}, Store: nopStore{}}, Scanner: &Scanner{Step: time.Second, Max: 5 * time.Second},
		Alerts: alerts, Floor: 50 * time.Millisecond, IPPepper: []byte("muoi-ip-0123456789"), IPHashKey: []byte(testIPHashKey),
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Now:    func() time.Time { return time.Date(2026, 12, 12, 10, 0, 0, 0, time.UTC) },
		Sleep:  func(_ context.Context, d time.Duration) { slept = append(slept, d) }}
	return h, &slept
}

func serve(h http.Handler, path string) *httptest.ResponseRecorder {
	mux := http.NewServeMux()
	mux.Handle(Path, h)
	rec := httptest.NewRecorder()
	req := httptest.NewRequest(http.MethodGet, path, nil)
	req.RemoteAddr = "203.0.113.7:5000"
	mux.ServeHTTP(rec, req)
	return rec
}

const goodCode = "AbCdEfGhIjKlMnOpQrStUv12"

// QT-VC8: bài kiểm thử cố định so tập khoá phản hồi với đúng bốn tên trường.
func TestResponseHasExactlyFourFields(t *testing.T) {
	h, slept := newHandler(&sink{})
	rec := serve(h, "/api/v1/verification-codes/"+goodCode)
	if rec.Code != 200 || rec.Header().Get("Cache-Control") != "no-store" {
		t.Fatalf("status %d, cache %q", rec.Code, rec.Header().Get("Cache-Control"))
	}
	var body map[string]map[string]any
	if err := json.Unmarshal(rec.Body.Bytes(), &body); err != nil {
		t.Fatal(err)
	}
	if len(body) != 1 {
		t.Fatal("chỉ có khoá data")
	}
	var keys []string
	for k := range body["data"] {
		keys = append(keys, k)
	}
	sort.Strings(keys)
	if strings.Join(keys, ",") != "anchored_at,event_category,integrity_status,is_valid" {
		t.Fatalf("tập khoá sai: %v", keys)
	}
	d := body["data"]
	if d["is_valid"] != false || d["anchored_at"] != nil || d["event_category"] != nil || d["integrity_status"] != nil {
		t.Fatalf("mã không tra được: is_valid=false, ba trường null; được %v", d)
	}
	if len(*slept) != 1 || (*slept)[0] != 50*time.Millisecond {
		t.Fatalf("phải đệm tới thời gian tối thiểu, được %v", *slept)
	}
}

func TestBadFormatIs400(t *testing.T) {
	h, _ := newHandler(&sink{})
	for _, p := range []string{"/api/v1/verification-codes/ngan", "/api/v1/verification-codes/" + goodCode + "?x=1",
		"/api/v1/verification-codes/" + strings.Repeat("a", 65), "/api/v1/verification-codes/abc*def0123456789012345"} {
		if rec := serve(h, p); rec.Code != 400 {
			t.Fatalf("%s: muốn 400, được %d", p, rec.Code)
		}
	}
}

func TestScanningDelayThenBlockAndAlert(t *testing.T) {
	alerts := &sink{}
	h, slept := newHandler(alerts)
	for i := 1; i <= 50; i++ {
		if rec := serve(h, "/api/v1/verification-codes/"+goodCode); rec.Code != 200 {
			t.Fatalf("lần %d: %d", i, rec.Code)
		}
	}
	// Lần 11 trở đi có độ trễ cộng thêm.
	if (*slept)[10] <= 50*time.Millisecond || (*slept)[9] != 50*time.Millisecond {
		t.Fatalf("độ trễ tăng dần sau 10 lần: %v", (*slept)[8:12])
	}
	rec := serve(h, "/api/v1/verification-codes/"+goodCode)
	if rec.Code != 429 || rec.Header().Get("Retry-After") == "" {
		t.Fatalf("sau 50 lần trong một giờ phải chặn 429, được %d", rec.Code)
	}
	if len(alerts.evs) != 1 || alerts.evs[0].EventName != "security.alert_raised" ||
		!strings.Contains(string(alerts.evs[0].Payload), "verification_code_scanning") {
		t.Fatalf("phải sinh đúng một cảnh báo: %+v", alerts.evs)
	}
}

func TestClientIPTrustsOnlyProxies(t *testing.T) {
	_, n, _ := net.ParseCIDR("10.0.0.0/8")
	r := httptest.NewRequest(http.MethodGet, "/", nil)
	r.RemoteAddr = "10.1.1.1:1"
	r.Header.Set("X-Forwarded-For", "198.51.100.9, 10.2.2.2")
	if ClientIP(r, []*net.IPNet{n}).String() != "198.51.100.9" {
		t.Fatal("qua proxy tin cậy thì lấy IP ngoài cùng không tin cậy")
	}
	r.RemoteAddr = "203.0.113.1:1"
	if ClientIP(r, []*net.IPNet{n}).String() != "203.0.113.1" {
		t.Fatal("không qua proxy tin cậy thì bỏ X-Forwarded-For")
	}
}

type oneResolver struct{ key store.RecordKey }

func (o oneResolver) Resolve(_ context.Context, code string) (store.RecordKey, bool, error) {
	return o.key, code == goodCode, nil
}

type statusStore struct {
	nopStore
	st store.RecordStatus
}

func (s statusStore) RecordStatuses(context.Context, []store.RecordKey) ([]store.RecordStatus, error) {
	return []store.RecordStatus{s.st}, nil
}
func (statusStore) CategoryForRecord(context.Context, ledger.RecordType, string) (*string, error) {
	c := "case_decision"
	return &c, nil
}

type fixedAdapter struct {
	*ledger.BesuAdapter
	n   ledger.Network
	err error
}

func (f fixedAdapter) Network() ledger.Network                    { return f.n }
func (f fixedAdapter) Verify(context.Context, ledger.Batch) error { return f.err }

func TestLookupIntegrityOnPrimary(t *testing.T) {
	at := time.Date(2026, 12, 12, 10, 0, 0, 0, time.UTC)
	reg, _ := ledger.NewRegistry(fixedAdapter{n: ledger.NetworkLocalHashChain}, &ledger.BesuAdapter{}, ledger.NDAChainAdapter{})
	mk := func(primary ledger.Status) *Service {
		anchors := []store.AnchorView{
			{Anchor: store.Anchor{Network: ledger.NetworkLocalHashChain, Role: ledger.RolePrimary, Status: primary, ConfirmedAt: &at}},
			{Anchor: store.Anchor{Network: ledger.NetworkBesu, Role: ledger.RoleSecondary, Status: ledger.StatusPending}},
		}
		return &Service{Resolver: oneResolver{}, Registry: reg, Store: statusStore{st: store.RecordStatus{Anchors: anchors}}}
	}
	res, _ := mk(ledger.StatusConfirmed).Lookup(context.Background(), goodCode)
	if !res.IsValid || *res.IntegrityStatus != "confirmed" || !res.AnchoredAt.Equal(at) || *res.EventCategory != "case_decision" {
		t.Fatalf("secondary đang chờ không làm kết quả thành pending: %+v", res)
	}
	res, _ = mk(ledger.StatusSubmitted).Lookup(context.Background(), goodCode)
	if *res.IntegrityStatus != "pending" || res.AnchoredAt != nil {
		t.Fatalf("primary submitted thì pending, không có thời điểm: %+v", res)
	}
	res, _ = mk(ledger.StatusConfirmed).Lookup(context.Background(), "khongtontai0123456789012")
	if res.IsValid {
		t.Fatal("mã không có phải is_valid = false")
	}
}
