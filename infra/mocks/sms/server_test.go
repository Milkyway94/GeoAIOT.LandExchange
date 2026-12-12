package main

import (
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func newTS(t *testing.T, cfg Config) *httptest.Server {
	t.Helper()
	if cfg.Scenario == "" {
		cfg.Scenario = ScenarioNormal
	}
	ts := httptest.NewServer(NewServer(cfg, slog.New(slog.NewTextHandler(io.Discard, nil))).Handler())
	t.Cleanup(ts.Close)
	return ts
}

func call(t *testing.T, ts *httptest.Server, method, path, token, body string) (int, map[string]any) {
	t.Helper()
	req, _ := http.NewRequest(method, ts.URL+path, strings.NewReader(body))
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	var m map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&m)
	return resp.StatusCode, m
}

const okBody = `{"to":"0912345678","brandname":"STNMT-CT","text":"Ho so da tiep nhan","client_ref":"r1"}`

func TestSendIdempotentByClientRef(t *testing.T) {
	ts := newTS(t, Config{Token: "tk", Brandname: "STNMT-CT"})
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", okBody); code != http.StatusUnauthorized {
		t.Fatalf("thiếu token phải 401, được %d", code)
	}
	_, a := call(t, ts, "POST", "/sms/v1/messages", "tk", okBody)
	_, b := call(t, ts, "POST", "/sms/v1/messages", "tk", okBody)
	if a["message_id"] == nil || a["message_id"] != b["message_id"] {
		t.Fatalf("cùng client_ref phải cùng message_id: %v %v", a, b)
	}
	_, list := call(t, ts, "GET", "/mock/messages", "", "")
	if n := len(list["data"].([]any)); n != 1 {
		t.Fatalf("muốn 1 tin, được %d", n)
	}
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "tk", strings.Replace(okBody, "STNMT-CT", "KHAC", 1)); code != http.StatusUnprocessableEntity {
		t.Fatal("brandname sai phải 422")
	}
}

func TestValidationAndScenarios(t *testing.T) {
	ts := newTS(t, Config{MaxLength: 10})
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", `{"to":"12","text":"x","client_ref":"r"}`); code != http.StatusBadRequest {
		t.Fatal("số sai phải 400")
	}
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", okBody); code != http.StatusUnprocessableEntity {
		t.Fatal("quá dài phải 422")
	}
	short := `{"to":"0912345678","text":"ngan","client_ref":"r2"}`
	call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"unavailable"}`)
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", short); code != http.StatusServiceUnavailable {
		t.Fatal("unavailable phải 503")
	}
	call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"rejected"}`)
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", short); code != http.StatusUnprocessableEntity {
		t.Fatal("rejected phải 422")
	}
	call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"flaky","fail_count":1}`)
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", short); code != http.StatusServiceUnavailable {
		t.Fatal("flaky lần đầu phải 503")
	}
	if code, _ := call(t, ts, "POST", "/sms/v1/messages", "", short); code != http.StatusAccepted {
		t.Fatal("flaky lần hai phải 202")
	}
	if code, _ := call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"x"}`); code != http.StatusBadRequest {
		t.Fatal("kịch bản lạ phải 400")
	}
	if code, _ := call(t, ts, "DELETE", "/mock/messages", "", ""); code != http.StatusNoContent {
		t.Fatal("xoá phải 204")
	}
}
