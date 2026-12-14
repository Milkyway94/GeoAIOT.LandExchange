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

func newTest(t *testing.T, token string) *httptest.Server {
	t.Helper()
	cfg := Config{DefaultScenario: ScenarioNormal, Token: token, TimeoutDelay: 50 * time.Millisecond,
		SlowDelay: 10 * time.Millisecond, FlakyFailCount: 2}
	ts := httptest.NewServer(NewServer(cfg, NewStore(), slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(ts.Close)
	return ts
}

func call(t *testing.T, ts *httptest.Server, method, path, body string, headers map[string]string) (int, map[string]any, http.Header) {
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
	var out map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&out)
	return resp.StatusCode, out, resp.Header
}

func data(m map[string]any) map[string]any { d, _ := m["data"].(map[string]any); return d }

func openAccount(t *testing.T, ts *httptest.Server) string {
	t.Helper()
	code, out, _ := call(t, ts, "POST", "/treasury/v1/holding-accounts",
		`{"case_code":"HS-GL-0001","expected_amount_vnd":100000000,"client_ref":"ref-1"}`, nil)
	if code != http.StatusCreated {
		t.Fatalf("mở tài khoản: %d %v", code, out)
	}
	return data(out)["account_no"].(string)
}

func TestHoldingAccountLifecycle(t *testing.T) {
	ts := newTest(t, "")
	no := openAccount(t, ts)

	// Cùng client_ref: trả lại tài khoản cũ.
	code, out, _ := call(t, ts, "POST", "/treasury/v1/holding-accounts",
		`{"case_code":"HS-GL-0001","expected_amount_vnd":100000000,"client_ref":"ref-1"}`, nil)
	if code != http.StatusOK || data(out)["account_no"] != no {
		t.Fatalf("idempotent: %d %v", code, out)
	}
	// Cùng client_ref, khác nội dung: 409.
	if code, _, _ := call(t, ts, "POST", "/treasury/v1/holding-accounts",
		`{"case_code":"HS-GL-0002","expected_amount_vnd":1,"client_ref":"ref-1"}`, nil); code != http.StatusConflict {
		t.Fatalf("muốn 409, được %d", code)
	}

	if code, _, _ := call(t, ts, "POST", "/mock/deposits", `{"account_no":"`+no+`","amount_vnd":100000000}`, nil); code != http.StatusCreated {
		t.Fatalf("nộp tiền: %d", code)
	}
	code, out, _ = call(t, ts, "GET", "/treasury/v1/holding-accounts/"+no, "", nil)
	if code != http.StatusOK || data(out)["balance_vnd"].(float64) != 100000000 || data(out)["status"] != AccountOpen {
		t.Fatalf("kiểm tài khoản: %d %v", code, out)
	}

	// Vượt số dư: 409.
	if code, out, _ := call(t, ts, "POST", "/treasury/v1/disbursement-requests",
		`{"request_ref":"dn-0","account_no":"`+no+`","kind":"release","amount_vnd":200000000,"beneficiary_ref":"ben-1","legal_basis":"HĐ công chứng GL"}`, nil); code != http.StatusConflict || out["error"].(map[string]any)["code"] != "insufficient_balance" {
		t.Fatalf("vượt số dư: %d %v", code, out)
	}
	body := `{"request_ref":"dn-1","account_no":"` + no + `","kind":"release","amount_vnd":100000000,"beneficiary_ref":"ben-1","legal_basis":"HĐ công chứng GL"}`
	code, out, _ = call(t, ts, "POST", "/treasury/v1/disbursement-requests", body, nil)
	if code != http.StatusCreated || data(out)["status"] != DisbursementExecuted || data(out)["treasury_ref"] == nil {
		t.Fatalf("giải ngân: %d %v", code, out)
	}
	id := data(out)["request_id"].(string)
	if code, again, _ := call(t, ts, "POST", "/treasury/v1/disbursement-requests", body, nil); code != http.StatusOK || data(again)["request_id"] != id {
		t.Fatalf("idempotent đề nghị: %d %v", code, again)
	}
	if code, got, _ := call(t, ts, "GET", "/treasury/v1/disbursement-requests/"+id, "", nil); code != http.StatusOK || data(got)["kind"] != KindRelease {
		t.Fatalf("tra đề nghị: %d %v", code, got)
	}
	code, out, _ = call(t, ts, "GET", "/treasury/v1/holding-accounts/"+no, "", nil)
	if data(out)["status"] != AccountClosed || data(out)["balance_vnd"].(float64) != 0 || len(out["entries"].([]any)) != 2 {
		t.Fatalf("sau giải ngân: %d %v", code, out)
	}
	if code, _, _ := call(t, ts, "GET", "/treasury/v1/holding-accounts/khong-co", "", nil); code != http.StatusNotFound {
		t.Fatalf("muốn 404, được %d", code)
	}
}

func TestValidationAndAuth(t *testing.T) {
	ts := newTest(t, "tok")
	auth := map[string]string{"Authorization": "Bearer tok"}
	if code, _, _ := call(t, ts, "GET", "/treasury/v1/statements", "", nil); code != http.StatusUnauthorized {
		t.Fatalf("thiếu token: %d", code)
	}
	bad := []string{
		`{"case_code":"","expected_amount_vnd":1,"client_ref":"r"}`,
		`{"case_code":"a","expected_amount_vnd":0,"client_ref":"r"}`,
		`{"case_code":"a","expected_amount_vnd":1.5,"client_ref":"r"}`,
		`{"case_code":"a","expected_amount_vnd":1,"client_ref":"r","la":1}`,
	}
	for _, b := range bad {
		if code, _, _ := call(t, ts, "POST", "/treasury/v1/holding-accounts", b, auth); code != http.StatusBadRequest {
			t.Errorf("%s: muốn 400, được %d", b, code)
		}
	}
	if code, _, _ := call(t, ts, "GET", "/treasury/v1/statements?from=13-12-2026", "", auth); code != http.StatusBadRequest {
		t.Fatalf("ngày sai: %d", code)
	}
}

func TestTransportScenarios(t *testing.T) {
	ts := newTest(t, "")
	cases := map[string]int{
		ScenarioHTTP500: 500, ScenarioHTTP502: 502, ScenarioHTTP503: 503, ScenarioHTTP504: 504,
		ScenarioHTTP429: 429, ScenarioHTTP401: 401, ScenarioHTTP403: 403, ScenarioTimeout: 504,
		ScenarioContract: 200, ScenarioSlow: 200, "khong-co": 400,
	}
	for sc, want := range cases {
		code, _, h := call(t, ts, "GET", "/treasury/v1/statements", "", map[string]string{HeaderScenario: sc})
		if code != want {
			t.Errorf("%s: muốn %d, được %d", sc, want, code)
		}
		if sc == ScenarioHTTP429 && h.Get("Retry-After") != "300" {
			t.Errorf("thiếu Retry-After")
		}
		if sc == ScenarioContract && h.Get("X-Mock-Error-Class") != "contract" {
			t.Errorf("thiếu X-Mock-Error-Class")
		}
	}
	h := map[string]string{HeaderScenario: ScenarioFlaky, HeaderRequestID: "r-1"}
	for i, want := range []int{503, 503, 200} {
		if code, _, _ := call(t, ts, "GET", "/treasury/v1/statements", "", h); code != want {
			t.Fatalf("flaky lần %d: muốn %d, được %d", i+1, want, code)
		}
	}
}

func TestDriftScenariosOnStatement(t *testing.T) {
	ts := newTest(t, "")
	no := openAccount(t, ts)
	_, dep, _ := call(t, ts, "POST", "/mock/deposits", `{"account_no":"`+no+`","amount_vnd":100000000}`, nil)
	ref := data(dep)["treasury_ref"].(string)
	items := func(sc string, extra map[string]string) []any {
		h := map[string]string{HeaderScenario: sc}
		for k, v := range extra {
			h[k] = v
		}
		_, out, _ := call(t, ts, "GET", "/treasury/v1/statements", "", h)
		return out["items"].([]any)
	}
	normal := items(ScenarioNormal, nil)[0].(map[string]any)
	if !strings.Contains(normal["memo"].(string), "HS-GL-0001") {
		t.Fatalf("nội dung chuẩn phải chứa mã hồ sơ: %v", normal)
	}
	if m := items(ScenarioMemoMismatch, nil)[0].(map[string]any); strings.Contains(m["memo"].(string), "HS-GL-0001") {
		t.Fatalf("memo_mismatch: %v", m)
	}
	if m := items(ScenarioAmountMismatch, nil)[0].(map[string]any); m["amount_vnd"].(float64) != 100000000-amountDriftVND {
		t.Fatalf("amount_mismatch: %v", m)
	}
	if n := len(items(ScenarioMissingEntry, nil)); n != 0 {
		t.Fatalf("missing_entry: còn %d", n)
	}
	if n := len(items(ScenarioMissingEntry, map[string]string{HeaderTarget: "khac"})); n != 1 {
		t.Fatalf("missing_entry với target khác: còn %d", n)
	}
	if n := len(items(ScenarioMissingEntry, map[string]string{HeaderTarget: ref})); n != 0 {
		t.Fatalf("missing_entry với target: còn %d", n)
	}
	// Kịch bản không sửa dữ liệu gốc.
	if m := items(ScenarioNormal, nil)[0].(map[string]any); m["amount_vnd"].(float64) != 100000000 {
		t.Fatalf("dữ liệu gốc bị sửa: %v", m)
	}
}

func TestDisbursementRejectedAndRuntimeScenario(t *testing.T) {
	ts := newTest(t, "")
	no := openAccount(t, ts)
	call(t, ts, "POST", "/mock/deposits", `{"account_no":"`+no+`","amount_vnd":5}`, nil)
	if code, _, _ := call(t, ts, "PUT", "/mock/scenario", `{"scenario":"khong-co"}`, nil); code != http.StatusBadRequest {
		t.Fatalf("kịch bản lạ: %d", code)
	}
	if code, _, _ := call(t, ts, "PUT", "/mock/scenario", `{"scenario":"disbursement_rejected"}`, nil); code != http.StatusOK {
		t.Fatalf("đặt kịch bản: %d", code)
	}
	_, list, _ := call(t, ts, "GET", "/mock/scenarios", "", nil)
	if list["current"] != ScenarioDisbursementRejected {
		t.Fatalf("GET /mock/scenarios: %v", list)
	}
	code, out, _ := call(t, ts, "POST", "/treasury/v1/disbursement-requests",
		`{"request_ref":"dn-9","account_no":"`+no+`","kind":"refund","amount_vnd":5,"beneficiary_ref":"ben","legal_basis":"lệnh GL"}`, nil)
	if code != http.StatusUnprocessableEntity || data(out)["status"] != DisbursementRejected || data(out)["reject_reason"] == nil {
		t.Fatalf("từ chối: %d %v", code, out)
	}
	_, acc, _ := call(t, ts, "GET", "/treasury/v1/holding-accounts/"+no, "", map[string]string{HeaderScenario: ScenarioNormal})
	if data(acc)["balance_vnd"].(float64) != 5 {
		t.Fatalf("bị từ chối mà số dư đổi: %v", acc)
	}
	if code, _, _ := call(t, ts, "DELETE", "/mock/state", "", nil); code != http.StatusNoContent {
		t.Fatalf("xoá trạng thái: %d", code)
	}
	if code, _, _ := call(t, ts, "GET", "/treasury/v1/holding-accounts/"+no, "", map[string]string{HeaderScenario: ScenarioNormal}); code != http.StatusNotFound {
		t.Fatalf("sau xoá: %d", code)
	}
}

func TestDepositNotificationSigned(t *testing.T) {
	var got [][]byte
	var sigs, stamps []string
	recv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		b, _ := io.ReadAll(r.Body)
		got, sigs, stamps = append(got, b), append(sigs, r.Header.Get(HeaderSignature)), append(stamps, r.Header.Get(HeaderSignatureTimestamp))
		w.WriteHeader(http.StatusCreated)
	}))
	defer recv.Close()
	cfg := Config{DefaultScenario: ScenarioNormal, TimeoutDelay: 50 * time.Millisecond, SlowDelay: 10 * time.Millisecond,
		FlakyFailCount: 2, WebhookURL: recv.URL, WebhookSecret: "khoa-tb"}
	ts := httptest.NewServer(NewServer(cfg, NewStore(), slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	defer ts.Close()
	no := openAccount(t, ts)
	code, out, _ := call(t, ts, "POST", "/mock/deposits", `{"account_no":"`+no+`","amount_vnd":100000000}`,
		map[string]string{HeaderScenario: ScenarioWebhookDuplicate})
	if code != http.StatusCreated || len(got) != 2 || string(got[0]) != string(got[1]) {
		t.Fatalf("thông báo trùng: %d %v %d", code, out, len(got))
	}
	sec, _ := strconv.ParseInt(stamps[0], 10, 64)
	if sigs[0] != signBody("khoa-tb", time.Unix(sec, 0), got[0]) {
		t.Fatal("chữ ký thông báo sai")
	}
	var p map[string]any
	_ = json.Unmarshal(got[0], &p)
	if p["amount_vnd"].(float64) != 100000000 || p["direction"] != "credit" || p["notification_ref"] == "" {
		t.Fatalf("nội dung: %v", p)
	}
	_, out, _ = call(t, ts, "POST", "/mock/deposits", `{"account_no":"`+no+`","amount_vnd":5}`,
		map[string]string{HeaderScenario: ScenarioWebhookBadSignature})
	wh := out["webhook"].(map[string]any)
	if wh["headers"].(map[string]any)[HeaderSignature] == sigs[0] || len(got) != 3 {
		t.Fatal("kịch bản chữ ký sai")
	}
}
