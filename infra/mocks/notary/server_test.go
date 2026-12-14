package main

import (
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strconv"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

const (
	reqSecret = "khoa-yeu-cau-kiem-thu"
	whSecret  = "khoa-webhook-kiem-thu"
)

func newTest(t *testing.T, whURL string) *httptest.Server {
	t.Helper()
	cfg := Config{BaseConfig{DefaultScenario: ScenarioNormal, RequestSecret: reqSecret, WebhookSecret: whSecret,
		WebhookURL: whURL, TimeoutDelay: 50 * time.Millisecond, SlowDelay: 10 * time.Millisecond, FlakyFailCount: 2}}
	ts := httptest.NewServer(NewServer(cfg, NewStore(), slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(ts.Close)
	return ts
}

func call(t *testing.T, ts *httptest.Server, method, path, body string, hdr map[string]string) (int, map[string]any) {
	t.Helper()
	req, err := http.NewRequest(method, ts.URL+path, strings.NewReader(body))
	if err != nil {
		t.Fatal(err)
	}
	now := time.Now()
	req.Header.Set(HeaderSignature, signBody(reqSecret, now, []byte(body)))
	req.Header.Set(HeaderSignatureTimestamp, strconv.FormatInt(now.Unix(), 10))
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
	return resp.StatusCode, out
}

func data(m map[string]any) map[string]any { d, _ := m["data"].(map[string]any); return d }

const dossier = `{"dossier_ref":"HS-CC-1","case_code":"CT-GL-001","case_type":"transfer","parcel_ref":"GL-000001",
"price_vnd":2850000000,"article55":{"clause_1":"pass","clause_2":"pass","clause_3":"pass","clause_4":"pass",
"not_restricted":"pass","court_data_as_of":"2026-12-01","court_data_note":"Dữ liệu Toà án nhập tay (giả lập)"},
"restriction_recheck_result":"clear","restriction_recheck_at":"2026-12-14T09:00:00+07:00",
"party_refs":["P-GL-1","P-GL-2"],"authorization_document_ref":""}`

func TestSubmitAndDecide(t *testing.T) {
	var hits atomic.Int32
	var lastBody atomic.Value
	recv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		b, _ := io.ReadAll(r.Body)
		sec, _ := strconv.ParseInt(r.Header.Get(HeaderSignatureTimestamp), 10, 64)
		if verifyBody(whSecret, r.Header.Get(HeaderSignature), r.Header.Get(HeaderSignatureTimestamp), b, time.Unix(sec, 0), time.Minute) {
			hits.Add(1)
		}
		lastBody.Store(b)
		w.WriteHeader(201)
	}))
	defer recv.Close()
	ts := newTest(t, recv.URL)
	code, out := call(t, ts, "POST", "/notary/v1/dossiers", dossier, nil)
	if code != 201 || data(out)["status"] != DossierReceived {
		t.Fatalf("gửi: %d %v", code, out)
	}
	id := data(out)["dossier_id"].(string)
	if code, _ = call(t, ts, "POST", "/notary/v1/dossiers", dossier, nil); code != 200 {
		t.Fatalf("gửi lại: %d", code)
	}
	code, out = call(t, ts, "POST", "/mock/dossiers/"+id+"/decide", `{"outcome":"notarized"}`, map[string]string{HeaderScenario: ScenarioWebhookDuplicate})
	if code != 200 || hits.Load() != 2 {
		t.Fatalf("quyết định: %d %v, webhook hợp lệ %d", code, out, hits.Load())
	}
	var p map[string]any
	_ = json.Unmarshal(lastBody.Load().([]byte), &p)
	if p["outcome"] != "notarized" || p["contract_no"] == nil || p["document"] == nil {
		t.Fatalf("payload: %v", p)
	}
	if code, _ = call(t, ts, "POST", "/mock/dossiers/"+id+"/decide", `{"outcome":"refused","refusal_reason":"x"}`, nil); code != 409 {
		t.Fatalf("đã có kết quả: %d", code)
	}
}

func TestRestrictionAndValidation(t *testing.T) {
	ts := newTest(t, "")
	if code, _ := call(t, ts, "POST", "/notary/v1/dossiers", strings.Replace(dossier, `"clear"`, `"blocked"`, 1), nil); code != 422 {
		t.Fatalf("có ngăn chặn phải 422: %d", code)
	}
	if code, _ := call(t, ts, "POST", "/notary/v1/dossiers", strings.Replace(dossier, `"clause_4":"pass",`, ``, 1), nil); code != 400 {
		t.Fatalf("thiếu khoản 4 phải 400: %d", code)
	}
	// Từ vựng verification_result của sàn (T3.8): manual_check nhận, manual_review (từ vựng cũ T3.1) bị từ chối.
	review := strings.Replace(strings.Replace(dossier, `"clause_3":"pass"`, `"clause_3":"manual_review"`, 1), "HS-CC-1", "HS-CC-R", 1)
	if code, _ := call(t, ts, "POST", "/notary/v1/dossiers", review, nil); code != 400 {
		t.Fatalf("manual_review phải 400: %d", code)
	}
	check := strings.Replace(strings.Replace(dossier, `"clause_3":"pass"`, `"clause_3":"manual_check"`, 1), "HS-CC-1", "HS-CC-M", 1)
	if code, _ := call(t, ts, "POST", "/notary/v1/dossiers", check, nil); code != 201 {
		t.Fatalf("manual_check phải 201: %d", code)
	}
	code, out := call(t, ts, "POST", "/notary/v1/dossiers", dossier, nil)
	id := data(out)["dossier_id"].(string)
	if code != 201 {
		t.Fatal(code)
	}
	if code, _ = call(t, ts, "POST", "/mock/dossiers/"+id+"/decide", `{"outcome":"refused"}`, nil); code != 400 {
		t.Fatal("refused thiếu lý do phải 400")
	}
	_, out = call(t, ts, "POST", "/mock/dossiers/"+id+"/decide", `{"outcome":"refused","refusal_reason":"Thiếu văn bản (giả lập)"}`,
		map[string]string{HeaderScenario: ScenarioWebhookBadSignature})
	wh := data(out)["webhook"].(map[string]any)
	hdr := wh["headers"].(map[string]any)
	body, _ := json.Marshal(wh["body"])
	if verifyBody(whSecret, hdr[HeaderSignature].(string), hdr[HeaderSignatureTimestamp].(string), body, time.Now(), time.Minute) {
		t.Fatal("chữ ký sai không được kiểm đạt")
	}
	if code, _ := call(t, ts, "GET", "/notary/v1/dossiers/"+id, "", map[string]string{HeaderScenario: ScenarioHTTP504}); code != 504 {
		t.Fatal("504")
	}
}
