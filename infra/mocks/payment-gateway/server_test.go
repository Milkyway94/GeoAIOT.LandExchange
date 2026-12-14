package main

import (
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strconv"
	"strings"
	"sync"
	"testing"
	"time"
)

const (
	reqSecret = "khoa-yeu-cau-kiem-thu"
	whSecret  = "khoa-webhook-kiem-thu"
)

type sink struct {
	mu   sync.Mutex
	got  [][]byte
	sigs []string
	ts   []string
}

func newTest(t *testing.T, whURL string) *httptest.Server {
	t.Helper()
	cfg := Config{BaseConfig{DefaultScenario: ScenarioNormal, Token: "tk", RequestSecret: reqSecret,
		WebhookSecret: whSecret, WebhookURL: whURL, TimeoutDelay: 50 * time.Millisecond,
		SlowDelay: 10 * time.Millisecond, FlakyFailCount: 2}}
	ts := httptest.NewServer(NewServer(cfg, NewStore(), slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(ts.Close)
	return ts
}

func call(t *testing.T, ts *httptest.Server, method, path, body string, hdr map[string]string, sign bool) (int, map[string]any, http.Header) {
	t.Helper()
	req, err := http.NewRequest(method, ts.URL+path, strings.NewReader(body))
	if err != nil {
		t.Fatal(err)
	}
	req.Header.Set("Authorization", "Bearer tk")
	if sign {
		now := time.Now()
		req.Header.Set(HeaderSignature, signBody(reqSecret, now, []byte(body)))
		req.Header.Set(HeaderSignatureTimestamp, strconv.FormatInt(now.Unix(), 10))
	}
	for k, v := range hdr {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	var out map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&out)
	return resp.StatusCode, out, resp.Header
}

func data(m map[string]any) map[string]any { d, _ := m["data"].(map[string]any); return d }

const createBody = `{"order_code":"DN-GL-000001","amount_vnd":57350000,"transfer_memo":"CT-GL-001 GDDD","expires_at":"2026-12-20T16:00:00+07:00"}`

func TestCreateIdempotentAndConflict(t *testing.T) {
	ts := newTest(t, "")
	code, out, h := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, nil, true)
	if code != 201 || data(out)["status"] != StatusPending || h.Get("X-Mock-Simulated") != "true" {
		t.Fatalf("tạo: %d %v", code, out)
	}
	id := data(out)["payment_request_id"].(string)
	code, out, _ = call(t, ts, "POST", "/pg/v1/payment-requests", createBody, nil, true)
	if code != 200 || data(out)["payment_request_id"] != id {
		t.Fatalf("gọi lại: %d %v", code, out)
	}
	other := strings.Replace(createBody, "57350000", "57350001", 1)
	if code, _, _ = call(t, ts, "POST", "/pg/v1/payment-requests", other, nil, true); code != 409 {
		t.Fatalf("khác nội dung phải 409: %d", code)
	}
	if code, _, _ = call(t, ts, "POST", "/pg/v1/payment-requests", `{"order_code":"x","amount_vnd":1.5}`, nil, true); code != 400 {
		t.Fatalf("số thực phải 400: %d", code)
	}
}

func TestRequestSignatureRequired(t *testing.T) {
	ts := newTest(t, "")
	if code, _, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, nil, false); code != 401 {
		t.Fatalf("thiếu chữ ký phải 401: %d", code)
	}
	bad := map[string]string{HeaderSignature: "sha256=00", HeaderSignatureTimestamp: strconv.FormatInt(time.Now().Unix(), 10)}
	if code, _, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, bad, false); code != 401 {
		t.Fatalf("chữ ký sai phải 401: %d", code)
	}
	old := time.Now().Add(-time.Hour)
	stale := map[string]string{HeaderSignature: signBody(reqSecret, old, []byte(createBody)),
		HeaderSignatureTimestamp: strconv.FormatInt(old.Unix(), 10)}
	if code, _, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, stale, false); code != 401 {
		t.Fatalf("chữ ký quá hạn phải 401: %d", code)
	}
}

func TestTransportScenarios(t *testing.T) {
	ts := newTest(t, "")
	cases := map[string]int{ScenarioHTTP500: 500, ScenarioHTTP503: 503, ScenarioHTTP429: 429, ScenarioHTTP401: 401,
		ScenarioHTTP403: 403, ScenarioTimeout: 504, ScenarioContract: 200}
	for sc, want := range cases {
		code, _, h := call(t, ts, "GET", "/pg/v1/payment-requests/PG-GL-000001", "", map[string]string{HeaderScenario: sc}, false)
		if code != want {
			t.Fatalf("%s: %d, muốn %d", sc, code, want)
		}
		if sc == ScenarioHTTP429 && h.Get("Retry-After") != "300" {
			t.Fatal("thiếu Retry-After")
		}
		if sc == ScenarioContract && h.Get("X-Pg-Schema-Version") != "999" {
			t.Fatal("contract phải đặt phiên bản lạ")
		}
	}
	flaky := map[string]string{HeaderScenario: ScenarioFlaky, HeaderRequestID: "r-1"}
	for i, want := range []int{503, 503, 201} {
		if code, _, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, flaky, true); code != want {
			t.Fatalf("flaky lần %d: %d", i, code)
		}
	}
	if code, _, _ := call(t, ts, "GET", "/pg/v1/payment-requests/x", "", map[string]string{HeaderScenario: "khong-co"}, false); code != 400 {
		t.Fatal("kịch bản lạ phải 400")
	}
}

func TestAmountMismatchView(t *testing.T) {
	ts := newTest(t, "")
	_, out, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, map[string]string{HeaderScenario: ScenarioAmountMismatch}, true)
	if data(out)["amount_vnd"].(float64) != 57350000-amountDriftVND {
		t.Fatalf("lệch số tiền: %v", out)
	}
}

func TestCompleteSendsSignedWebhook(t *testing.T) {
	var s sink
	recv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		b, _ := io.ReadAll(r.Body)
		s.mu.Lock()
		s.got, s.sigs, s.ts = append(s.got, b), append(s.sigs, r.Header.Get(HeaderSignature)), append(s.ts, r.Header.Get(HeaderSignatureTimestamp))
		s.mu.Unlock()
		w.WriteHeader(200)
	}))
	defer recv.Close()
	ts := newTest(t, recv.URL)
	_, out, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, nil, true)
	id := data(out)["payment_request_id"].(string)

	code, out, _ := call(t, ts, "POST", "/mock/payment-requests/"+id+"/complete", `{"status":"succeeded"}`,
		map[string]string{HeaderScenario: ScenarioWebhookDuplicate}, false)
	if code != 200 {
		t.Fatalf("complete: %d %v", code, out)
	}
	if len(s.got) != 2 || string(s.got[0]) != string(s.got[1]) {
		t.Fatalf("webhook_duplicate phải gửi hai lần cùng nội dung: %d", len(s.got))
	}
	sec, _ := strconv.ParseInt(s.ts[0], 10, 64)
	if !verifyBody(whSecret, s.sigs[0], s.ts[0], s.got[0], time.Unix(sec, 0), time.Minute) {
		t.Fatal("chữ ký webhook phải kiểm được bằng khoá webhook")
	}
	var p map[string]any
	_ = json.Unmarshal(s.got[0], &p)
	if p["status"] != "succeeded" || p["amount_vnd"].(float64) != 57350000 || p["provider_txn_ref"] == "" || p["paid_at"] == nil {
		t.Fatalf("payload: %v", p)
	}
	if code, _, _ = call(t, ts, "POST", "/mock/payment-requests/"+id+"/complete", `{"status":"failed"}`, nil, false); code != 409 {
		t.Fatalf("đã ở trạng thái cuối phải 409: %d", code)
	}
	code, out, _ = call(t, ts, "GET", "/pg/v1/payment-requests/"+id, "", nil, false)
	if code != 200 || data(out)["receipt_no"] == nil {
		t.Fatalf("tra trạng thái: %d %v", code, out)
	}
}

func TestCompleteBadSignatureWithoutDelivery(t *testing.T) {
	ts := newTest(t, "")
	_, out, _ := call(t, ts, "POST", "/pg/v1/payment-requests", createBody, nil, true)
	id := data(out)["payment_request_id"].(string)
	_, out, _ = call(t, ts, "POST", "/mock/payment-requests/"+id+"/complete", `{"status":"expired"}`,
		map[string]string{HeaderScenario: ScenarioWebhookBadSignature}, false)
	wh := data(out)["webhook"].(map[string]any)
	hdr := wh["headers"].(map[string]any)
	body, _ := json.Marshal(wh["body"])
	if verifyBody(whSecret, hdr[HeaderSignature].(string), hdr[HeaderSignatureTimestamp].(string), body, time.Now(), time.Minute) {
		t.Fatal("webhook_bad_signature không được kiểm đạt")
	}
	if len(wh["deliveries"].([]any)) != 0 {
		t.Fatal("không có WebhookURL thì không gửi")
	}
}

func TestScenarioAdmin(t *testing.T) {
	ts := newTest(t, "")
	if code, _, _ := call(t, ts, "PUT", "/mock/scenario", `{"scenario":"http_503"}`, nil, false); code != 200 {
		t.Fatal("đặt kịch bản")
	}
	if code, _, _ := call(t, ts, "GET", "/pg/v1/payment-requests/x", "", nil, false); code != 503 {
		t.Fatal("kịch bản mặc định phải áp")
	}
	if code, _, _ := call(t, ts, "DELETE", "/mock/state", "", nil, false); code != 204 {
		t.Fatal("xoá trạng thái")
	}
}
