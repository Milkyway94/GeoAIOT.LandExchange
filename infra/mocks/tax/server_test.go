package main

import (
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strconv"
	"strings"
	"testing"
	"time"
)

const reqSecret = "khoa-yeu-cau-kiem-thu"

func newTest(t *testing.T, delay time.Duration) *httptest.Server {
	t.Helper()
	cfg := Config{BaseConfig: BaseConfig{DefaultScenario: ScenarioNormal, Token: "tk", RequestSecret: reqSecret,
		TimeoutDelay: 50 * time.Millisecond, SlowDelay: 10 * time.Millisecond, FlakyFailCount: 2}, ProcessingDelay: delay}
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
	req.Header.Set("Authorization", "Bearer tk")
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

const decl = `{"declaration_ref":"TK-REF-1","case_code":"CT-GL-001","case_type":"transfer","parcel_ref":"GL-000001",
"declared_price_vnd":2850000000,"reference_price_vnd":2000000000,
"parties":[{"role":"transferor","ref":"P-GL-1"},{"role":"transferee","ref":"P-GL-2"}]}`

func TestDeclarationAsyncNotice(t *testing.T) {
	ts := newTest(t, 30*time.Millisecond)
	code, out := call(t, ts, "POST", "/tax/v1/declarations", decl, nil)
	if code != 202 || data(out)["status"] != DeclProcessing {
		t.Fatalf("gửi: %d %v", code, out)
	}
	id := data(out)["declaration_id"].(string)
	if code, out = call(t, ts, "POST", "/tax/v1/declarations", decl, nil); code != 200 || data(out)["declaration_id"] != id {
		t.Fatalf("gửi lại: %d %v", code, out)
	}
	if code, _ = call(t, ts, "POST", "/tax/v1/declarations", strings.Replace(decl, "2850000000", "2850000001", 1), nil); code != 409 {
		t.Fatalf("khác nội dung: %d", code)
	}
	time.Sleep(50 * time.Millisecond)
	code, out = call(t, ts, "GET", "/tax/v1/declarations/"+id, "", nil)
	n, _ := data(out)["notice"].(map[string]any)
	if code != 200 || data(out)["status"] != DeclDetermined || n == nil {
		t.Fatalf("tra: %d %v", code, out)
	}
	// 2% và 0,5% trên 2.850.000.000 đồng.
	if n["total_vnd"].(float64) != 57000000+14250000 {
		t.Fatalf("tổng: %v", n)
	}
	no := n["tax_notice_no"].(string)
	conf := `{"confirmation_ref":"XN-1","amount_vnd":71250000,"treasury_ref":"KB-GL-1","paid_at":"2026-12-10T10:00:00+07:00"}`
	if code, out = call(t, ts, "POST", "/tax/v1/notices/"+no+"/payment-confirmations", conf, nil); code != 201 {
		t.Fatalf("xác nhận: %d %v", code, out)
	}
	if code, _ = call(t, ts, "POST", "/tax/v1/notices/"+no+"/payment-confirmations", conf, nil); code != 200 {
		t.Fatalf("xác nhận lại: %d", code)
	}
	wrong := strings.Replace(strings.Replace(conf, "71250000", "71200000", 1), "XN-1", "XN-2", 1)
	if code, out = call(t, ts, "POST", "/tax/v1/notices/"+no+"/payment-confirmations", wrong, nil); code != 422 {
		t.Fatalf("lệch số tiền: %d %v", code, out)
	}
	conf3 := strings.Replace(conf, "XN-1", "XN-3", 1)
	if code, _ = call(t, ts, "POST", "/tax/v1/notices/"+no+"/payment-confirmations", conf3,
		map[string]string{HeaderScenario: ScenarioAmountMismatch}); code != 422 {
		t.Fatalf("kịch bản amount_mismatch: %d", code)
	}
}

func TestDeclarationRejected(t *testing.T) {
	ts := newTest(t, 0)
	code, out := call(t, ts, "POST", "/tax/v1/declarations", decl, map[string]string{HeaderScenario: ScenarioDeclarationRejected})
	if code != 202 || data(out)["status"] != DeclRejected || data(out)["reject_reason"] == nil {
		t.Fatalf("từ chối: %d %v", code, out)
	}
}

func TestValidationAndTransport(t *testing.T) {
	ts := newTest(t, 0)
	if code, _ := call(t, ts, "POST", "/tax/v1/declarations", strings.Replace(decl, "2850000000", "2.5", 1), nil); code != 400 {
		t.Fatal("số thực phải 400")
	}
	if code, _ := call(t, ts, "POST", "/tax/v1/declarations", strings.Replace(decl, `"transfer"`, `"sale"`, 1), nil); code != 400 {
		t.Fatal("case_type lạ phải 400")
	}
	for sc, want := range map[string]int{ScenarioHTTP502: 502, ScenarioHTTP429: 429, ScenarioTimeout: 504, ScenarioContract: 200} {
		if code, _ := call(t, ts, "GET", "/tax/v1/declarations/x", "", map[string]string{HeaderScenario: sc}); code != want {
			t.Fatalf("%s: %d", sc, code)
		}
	}
	if code, _ := call(t, ts, "GET", "/tax/v1/declarations/khong-co", "", nil); code != 404 {
		t.Fatal("không có phải 404")
	}
}

func TestZeroDeclaredPriceOnlyForGiftAndInheritance(t *testing.T) {
	ts := newTest(t, 0)
	zero := strings.Replace(decl, "2850000000", "0", 1)
	cases := []struct {
		caseType string
		want     int
	}{
		{"gift", 202},
		{"inheritance", 202},
		{"transfer", 400},
		{"mortgage", 400},
		{"lease", 400},
	}
	for i, c := range cases {
		body := strings.Replace(strings.Replace(zero, `"transfer"`, `"`+c.caseType+`"`, 1),
			"TK-REF-1", "TK-REF-Z"+strconv.Itoa(i), 1)
		if code, out := call(t, ts, "POST", "/tax/v1/declarations", body, nil); code != c.want {
			t.Fatalf("%s giá 0: %d %v", c.caseType, code, out)
		}
	}
	neg := strings.Replace(strings.Replace(decl, "2850000000", "-1", 1), `"transfer"`, `"gift"`, 1)
	if code, _ := call(t, ts, "POST", "/tax/v1/declarations", neg, nil); code != 400 {
		t.Fatalf("giá âm phải 400: %d", code)
	}
}

func TestNoticePayerRolesFollowCaseType(t *testing.T) {
	ts := newTest(t, 0)
	cases := []struct{ caseType, pit, reg string }{
		{"transfer", "transferor", "transferee"},
		{"gift", "donee", "donee"},
		{"inheritance", "heir", "heir"},
	}
	for i, c := range cases {
		body := strings.Replace(strings.Replace(decl, `"transfer"`, `"`+c.caseType+`"`, 1),
			"TK-REF-1", "TK-REF-R"+strconv.Itoa(i), 1)
		code, out := call(t, ts, "POST", "/tax/v1/declarations", body, nil)
		if code != 202 {
			t.Fatalf("%s gửi: %d %v", c.caseType, code, out)
		}
		id := data(out)["declaration_id"].(string)
		_, out = call(t, ts, "GET", "/tax/v1/declarations/"+id, "", nil)
		n, _ := data(out)["notice"].(map[string]any)
		items, _ := n["items"].([]any)
		if len(items) != 2 {
			t.Fatalf("%s: %v", c.caseType, out)
		}
		got := map[string]string{}
		for _, it := range items {
			m := it.(map[string]any)
			got[m["fee_type"].(string)] = m["payer_role"].(string)
		}
		if got["personal_income_tax"] != c.pit || got["registration_fee"] != c.reg {
			t.Fatalf("%s: %v", c.caseType, got)
		}
	}
}
