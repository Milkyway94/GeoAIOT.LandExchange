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
		req.Header.Set("access_token", token)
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

const okBody = `{"phone":"84912345678","template_id":"case_state_changed.v1","template_data":{"title":"t"},"tracking_id":"a1"}`

func TestSendIdempotentByTrackingID(t *testing.T) {
	ts := newTS(t, Config{AccessToken: "tk"})
	if code, _ := call(t, ts, "POST", "/message/template", "sai", okBody); code != http.StatusUnauthorized {
		t.Fatalf("sai token phải 401, được %d", code)
	}
	_, a := call(t, ts, "POST", "/message/template", "tk", okBody)
	_, b := call(t, ts, "POST", "/message/template", "tk", okBody)
	if a["error"].(float64) != 0 || a["data"].(map[string]any)["msg_id"] != b["data"].(map[string]any)["msg_id"] {
		t.Fatalf("gửi lại cùng tracking_id phải trả cùng msg_id: %v %v", a, b)
	}
	_, list := call(t, ts, "GET", "/mock/messages", "", "")
	if n := len(list["data"].([]any)); n != 1 {
		t.Fatalf("muốn 1 tin, được %d", n)
	}
}

func TestScenarios(t *testing.T) {
	ts := newTS(t, Config{})
	if code, _ := call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"không-có"}`); code != http.StatusBadRequest {
		t.Fatal("kịch bản lạ phải 400")
	}
	call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"flaky","fail_count":1}`)
	if code, _ := call(t, ts, "POST", "/message/template", "", okBody); code != http.StatusServiceUnavailable {
		t.Fatalf("flaky lần đầu phải 503, được %d", code)
	}
	if code, m := call(t, ts, "POST", "/message/template", "", okBody); code != 200 || m["error"].(float64) != 0 {
		t.Fatalf("flaky lần hai phải thành công: %d %v", code, m)
	}
	call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"rejected"}`)
	if code, m := call(t, ts, "POST", "/message/template", "", strings.Replace(okBody, "a1", "a2", 1)); code != 200 || m["error"].(float64) == 0 {
		t.Fatalf("rejected phải trả error khác 0: %d %v", code, m)
	}
	call(t, ts, "PUT", "/mock/scenario", "", `{"scenario":"normal"}`)
	if _, m := call(t, ts, "POST", "/message/template", "", `{"phone":"123","template_id":"x","tracking_id":"y"}`); m["error"].(float64) == 0 {
		t.Fatal("số điện thoại sai phải lỗi")
	}
	if code, _ := call(t, ts, "DELETE", "/mock/messages", "", ""); code != http.StatusNoContent {
		t.Fatal("xoá phải 204")
	}
}

func TestMaskPhone(t *testing.T) {
	if got := maskPhone("84912345678"); strings.Contains(got, "12345") {
		t.Fatalf("chưa che: %s", got)
	}
}
