package connector

import (
	"context"
	"errors"
	"io"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/signature"
)

type recorder struct {
	mu   sync.Mutex
	recs []ilis.CallRecord
}

func (r *recorder) ObserveCall(_ context.Context, rec ilis.CallRecord) {
	r.mu.Lock()
	defer r.mu.Unlock()
	r.recs = append(r.recs, rec)
}

func (r *recorder) all() []ilis.CallRecord {
	r.mu.Lock()
	defer r.mu.Unlock()
	return append([]ilis.CallRecord(nil), r.recs...)
}

func newClient(t *testing.T, h http.Handler, secret string) (*Client, *recorder) {
	t.Helper()
	ts := httptest.NewServer(h)
	t.Cleanup(ts.Close)
	rec := &recorder{}
	c, err := New(Options{Endpoint: "payment_gateway", BaseURL: ts.URL, BearerToken: "tk", RequestSecret: []byte(secret),
		Timeout: time.Second, RatePerSec: 1000, RateBurst: 1000,
		Policy:  ilis.Policy{TransportBackoff: []time.Duration{time.Millisecond, time.Millisecond}, RateLimitBackoff: []time.Duration{time.Millisecond}},
		Breaker: ilis.NewBreaker(5, time.Minute, time.Now, nil), Observer: rec, SchemaHeader: "X-Pg-Schema-Version",
		Sleep: func(context.Context, time.Duration) error { return nil }})
	if err != nil {
		t.Fatal(err)
	}
	return c, rec
}

func okValidator(int, []byte) (int, error) { return 1, nil }

func TestRetryTransportThenSuccessAndSigned(t *testing.T) {
	var n atomic.Int32
	c, rec := newClient(t, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		body, _ := io.ReadAll(r.Body)
		v := signature.Verifier{Secrets: [][]byte{[]byte("k")}, Tolerance: time.Minute}
		if err := v.Verify(r.Header, body); err != nil || r.Header.Get("Authorization") != "Bearer tk" {
			w.WriteHeader(401)
			return
		}
		if n.Add(1) < 3 {
			w.WriteHeader(503)
			return
		}
		_, _ = w.Write([]byte(`{"data":{}}`))
	}), "k")
	r, err := c.Do(context.Background(), Request{Operation: "create", Method: "POST", Template: "/x", Path: "/x", Body: map[string]int64{"amount_vnd": 1}}, okValidator)
	if err != nil || r.Status != 200 {
		t.Fatalf("muốn thành công sau thử lại: %v", err)
	}
	recs := rec.all()
	if len(recs) != 3 || recs[0].ErrorClass != "unavailable" || recs[0].ResultCode != "http_503" || recs[2].ResultCode != "ok" || recs[2].RetryCount != 2 {
		t.Fatalf("nhật ký gọi: %+v", recs)
	}
}

func TestNoRetryAuthAndContract(t *testing.T) {
	for _, tc := range []struct {
		status int
		class  ilis.Class
		ec     string
	}{{401, ilis.ClassAuth, "auth"}, {400, ilis.ClassContract, "bad_request"}} {
		var n atomic.Int32
		c, rec := newClient(t, http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			n.Add(1)
			w.WriteHeader(tc.status)
		}), "")
		_, err := c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/x", Path: "/x"}, okValidator)
		if ClassOf(err) != tc.class || n.Load() != 1 || rec.all()[0].ErrorClass != tc.ec {
			t.Fatalf("%d: %v lần %d", tc.status, err, n.Load())
		}
	}
}

func TestAcceptBusinessStatusAndSchema(t *testing.T) {
	c, rec := newClient(t, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/schema" {
			w.Header().Set("X-Pg-Schema-Version", "999")
		}
		w.WriteHeader(409)
		_, _ = w.Write([]byte(`{"error":{"code":"conflicting_request"}}`))
	}), "")
	r, err := c.Do(context.Background(), Request{Operation: "create", Method: "POST", Template: "/x", Path: "/x", Body: struct{}{}, Accept: []int{409}}, okValidator)
	if err != nil || r.Status != 409 {
		t.Fatalf("409 nghiệp vụ: %v", err)
	}
	be, ok := AsBusiness(c.Business("create", r))
	if !ok || be.Code != "conflicting_request" {
		t.Fatal("BusinessError")
	}
	if rec.all()[0].ResultCode != "http_409" || rec.all()[0].ErrorClass != "" {
		t.Fatalf("nhật ký: %+v", rec.all()[0])
	}
	_, err = c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/schema", Path: "/schema"}, okValidator)
	if ClassOf(err) != ilis.ClassContract {
		t.Fatalf("lược đồ lạ: %v", err)
	}
	_, err = c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/ok", Path: "/ok"},
		func(int, []byte) (int, error) { return -1, errors.New("x") })
	if ClassOf(err) != ilis.ClassContract {
		t.Fatal("validator lỗi phải là contract")
	}
}

func TestNotFoundAndRateLimit(t *testing.T) {
	var n atomic.Int32
	c, _ := newClient(t, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/nf" {
			w.WriteHeader(404)
			return
		}
		n.Add(1)
		w.Header().Set("Retry-After", "1")
		w.WriteHeader(429)
	}), "")
	if _, err := c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/nf", Path: "/nf"}, okValidator); !IsNotFound(err) {
		t.Fatalf("404: %v", err)
	}
	_, err := c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/rl", Path: "/rl"}, okValidator)
	var e *Error
	if !errors.As(err, &e) || e.Class != ilis.ClassRateLimit || n.Load() != 2 || e.RetryAfter != time.Second {
		t.Fatalf("429: %v, %d lần", err, n.Load())
	}
	if !strings.Contains(e.Error(), "HTTP 429") {
		t.Fatal(e.Error())
	}
}

func TestBreakerOpens(t *testing.T) {
	c, rec := newClient(t, http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(502) }), "")
	for i := 0; i < 5; i++ {
		_, _ = c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/x", Path: "/x"}, okValidator)
	}
	_, err := c.Do(context.Background(), Request{Operation: "get", Method: "GET", Template: "/x", Path: "/x"}, okValidator)
	var e *Error
	if !errors.As(err, &e) || !e.CircuitOpen {
		t.Fatalf("bộ ngắt mạch: %v", err)
	}
	recs := rec.all()
	if recs[len(recs)-1].ResultCode != "circuit_open" {
		t.Fatal("phải ghi nhật ký khi mạch mở")
	}
}

func TestMaskPathAndOptions(t *testing.T) {
	got := MaskPath("/treasury/v1/statements", url.Values{"from": {"2026-12-01"}, "account": {"0123456789"}}, map[string]bool{"from": true})
	if got != "/treasury/v1/statements?account=•&from=2026-12-01" {
		t.Fatal(got)
	}
	if _, err := New(Options{Endpoint: "x", BaseURL: "ftp://a"}); err == nil {
		t.Fatal("BaseURL lạ")
	}
	if _, err := New(Options{Endpoint: "x", BaseURL: "http://a", Timeout: time.Second, RatePerSec: 1, RateBurst: 1}); err == nil {
		t.Fatal("thiếu Breaker, Observer")
	}
}
