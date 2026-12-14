package adminapi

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

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

const approver = "0193b8a4-7c1e-7d2a-9f3b-0000000000b2"

type fakeIntegrations struct {
	ep      store.Endpoint
	calls   []store.Call
	outbox  []events.Outbox
	patch   store.EndpointPatch
	after   *store.CallCursor
	filter  store.CallFilter
	exportN int
	open    bool
	lastWin store.VerboseWindow
}

func (f *fakeIntegrations) ListEndpoints(context.Context, store.Scope, time.Time) ([]store.Endpoint, store.EndpointMeta, error) {
	return []store.Endpoint{f.ep}, store.EndpointMeta{TotalConnectors: 1, Calls24h: 3}, nil
}

func (f *fakeIntegrations) GetEndpoint(_ context.Context, _ store.Scope, code string) (store.Endpoint, error) {
	if code != f.ep.Code {
		return store.Endpoint{}, apperr.New(apperr.NotFound)
	}
	return f.ep, nil
}

func (f *fakeIntegrations) PatchEndpoint(_ context.Context, _ store.Scope, code string, version int, p store.EndpointPatch,
	audit func(before, after store.Endpoint) ([]events.Outbox, error)) (store.Endpoint, error) {
	if version != f.ep.Version {
		return store.Endpoint{}, apperr.New(apperr.ConflictStaleVersion)
	}
	f.patch = p
	after := f.ep
	after.Version++
	if p.LatencyWarningMs != nil {
		after.LatencyWarningMs = *p.LatencyWarningMs
	}
	evs, err := audit(f.ep, after)
	f.outbox = append(f.outbox, evs...)
	return after, err
}

func (f *fakeIntegrations) ListCalls(_ context.Context, _ store.Scope, fl store.CallFilter, after *store.CallCursor, limit int) ([]store.Call, bool, error) {
	f.filter, f.after = fl, after
	if len(f.calls) > limit {
		return f.calls[:limit], true, nil
	}
	return f.calls, false, nil
}

func (f *fakeIntegrations) GetCall(_ context.Context, _ store.Scope, id string) (store.Call, error) {
	for _, c := range f.calls {
		if c.ID == id {
			return c, nil
		}
	}
	return store.Call{}, apperr.New(apperr.NotFound)
}

func (f *fakeIntegrations) ExportCalls(_ context.Context, _ store.Scope, _ store.CallFilter, max int,
	audit func(int) ([]events.Outbox, error)) ([]store.Call, int, error) {
	if f.exportN > max {
		return nil, f.exportN, apperr.New(apperr.ExportApprovalRequired)
	}
	evs, err := audit(len(f.calls))
	f.outbox = append(f.outbox, evs...)
	return f.calls, len(f.calls), err
}

func (f *fakeIntegrations) OpenVerboseWindow(_ context.Context, _ store.Scope, in store.VerboseWindow, now time.Time,
	audit func(store.VerboseWindow) ([]events.Outbox, error)) (store.VerboseWindow, error) {
	if f.open {
		return store.VerboseWindow{}, apperr.New(apperr.ConflictDuplicate)
	}
	f.open = true
	in.ID, in.StartedAt, in.ExpiresAt, in.PayloadRetentionDays = "0193b8a4-7c1e-7d2a-9f3b-0000000000c1", now,
		now.Add(time.Duration(in.DurationMinutes)*time.Minute), 7
	f.lastWin = in
	evs, err := audit(in)
	f.outbox = append(f.outbox, evs...)
	return in, err
}

func (f *fakeIntegrations) CloseVerboseWindow(_ context.Context, _ store.Scope, _, by string, now time.Time,
	audit func(store.VerboseWindow) ([]events.Outbox, error)) (store.VerboseWindow, error) {
	if !f.open {
		return store.VerboseWindow{}, apperr.New(apperr.NotFound)
	}
	f.open = false
	w := f.lastWin
	w.DisabledAt, w.DisabledByOfficerID = &now, &by
	evs, err := audit(w)
	f.outbox = append(f.outbox, evs...)
	return w, err
}

type fakeApprovers map[string]access.Context

func (f fakeApprovers) OfficerAccessByID(_ context.Context, id string) (access.Context, error) {
	c, ok := f[id]
	if !ok {
		return access.Context{}, access.ErrOfficerNotFound
	}
	return c, nil
}

func newIntegrations(perms ...string) (*http.ServeMux, *fakeIntegrations) {
	cron := "0 2 * * *"
	f := &fakeIntegrations{ep: store.Endpoint{Code: "ilis", Name: "VNPT iLIS", Status: "healthy", SyncMode: "scheduled",
		SyncScheduleCron: &cron, LatencyWarningMs: 1000, CircuitState: "closed", IsActive: true, Version: 3},
		calls: []store.Call{
			{ID: "0193b8a4-7c1e-7d2a-9f3b-0000000000d1", EndpointCode: "payment_gateway", Operation: "create_payment_request",
				Direction: "outbound", OccurredAt: time.Date(2026, 12, 14, 3, 0, 0, 0, time.UTC), ResultCode: "ok", TraceID: "t1"},
			{ID: "0193b8a4-7c1e-7d2a-9f3b-0000000000d2", EndpointCode: "treasury", Operation: "webhook",
				Direction: "inbound", OccurredAt: time.Date(2026, 12, 14, 2, 0, 0, 0, time.UTC), ResultCode: "ok", TraceID: "t2"},
		}}
	h := &Integrations{Handler: &Handler{Verifier: fakeVerifier{}, Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Access: fakeAccess{ctx: access.Context{OfficerID: officerA, Active: true, RoleCodes: []string{"system_admin"},
			PermissionCodes: perms, IsCityWide: true}}},
		Store: f, ExportMaxRecords: 500,
		Approvers: fakeApprovers{approver: {OfficerID: approver, Active: true,
			PermissionCodes: []string{access.PermIntegrationVerboseEnable}},
			"0193b8a4-7c1e-7d2a-9f3b-0000000000b3": {Active: true}}}
	mux := http.NewServeMux()
	h.Register(mux)
	return mux, f
}

func send(mux http.Handler, method, path, body string, hdr map[string]string) (*httptest.ResponseRecorder, map[string]any) {
	req := httptest.NewRequest(method, path, strings.NewReader(body))
	req.Header.Set("Authorization", "Bearer ok")
	for k, v := range hdr {
		req.Header.Set(k, v)
	}
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, req)
	var out map[string]any
	_ = json.Unmarshal(rec.Body.Bytes(), &out)
	return rec, out
}

func TestIntegrationsListAndGet(t *testing.T) {
	mux, _ := newIntegrations(access.PermIntegrationRead)
	rec, out := send(mux, "GET", "/api/v1/admin/integrations", "", nil)
	if rec.Code != 200 || out["meta"].(map[string]any)["calls_24h"].(float64) != 3 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	// QT-IL10: mỗi đầu nối có success_rate_24h; null khi không có lần gọi.
	first := out["data"].([]any)[0].(map[string]any)
	if v, ok := first["success_rate_24h"]; !ok || v != nil {
		t.Fatalf("success_rate_24h không lần gọi phải null: %v", first)
	}
	if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/ilis", "", nil); rec.Code != 200 {
		t.Fatal(rec.Code)
	}
	if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/khong-co", "", nil); rec.Code != 404 {
		t.Fatal(rec.Code)
	}
	if rec, _ := send(mux, "PATCH", "/api/v1/admin/integrations/ilis", `{}`, map[string]string{"If-Match": "3"}); rec.Code != 403 {
		t.Fatalf("PATCH cần config.integration: %d", rec.Code)
	}
}

func TestIntegrationsPatch(t *testing.T) {
	mux, f := newIntegrations(access.PermConfigIntegration)
	if rec, _ := send(mux, "PATCH", "/api/v1/admin/integrations/ilis", `{"latency_warning_ms":800}`, nil); rec.Code != 400 {
		t.Fatal("thiếu If-Match")
	}
	if rec, _ := send(mux, "PATCH", "/api/v1/admin/integrations/ilis", `{"status":"down"}`, map[string]string{"If-Match": "3"}); rec.Code != 400 {
		t.Fatal("trường chỉ đọc")
	}
	if rec, _ := send(mux, "PATCH", "/api/v1/admin/integrations/ilis", `{"sync_schedule_cron":"moi ngay"}`, map[string]string{"If-Match": "3"}); rec.Code != 400 {
		t.Fatal("cron sai")
	}
	if rec, _ := send(mux, "PATCH", "/api/v1/admin/integrations/ilis", `{"latency_warning_ms":800}`, map[string]string{"If-Match": "2"}); rec.Code != 409 {
		t.Fatal("version cũ")
	}
	rec, out := send(mux, "PATCH", "/api/v1/admin/integrations/ilis", `{"latency_warning_ms":800,"sync_schedule_cron":"0 3 * * *"}`,
		map[string]string{"If-Match": `W/"3"`})
	if rec.Code != 200 || out["data"].(map[string]any)["latency_warning_ms"].(float64) != 800 || *f.patch.SyncScheduleCron != "0 3 * * *" {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	if len(f.outbox) != 1 || !strings.Contains(string(f.outbox[0].Payload), "config_change") {
		t.Fatal("kiểm toán config_change")
	}
}

func TestApiCallsCursorAndFilters(t *testing.T) {
	mux, f := newIntegrations(access.PermIntegrationLogRead)
	rec, out := send(mux, "GET", "/api/v1/admin/integrations/api-calls?limit=1&endpoint_code=payment_gateway&min_latency_ms=10", "", nil)
	if rec.Code != 200 || f.filter.EndpointCode != "payment_gateway" || *f.filter.MinLatencyMs != 10 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	item := out["data"].([]any)[0].(map[string]any)
	if item["message_body_recorded"] != false || item["occurred_at"] != "2026-12-14T10:00:00+07:00" {
		t.Fatalf("%v", item)
	}
	next := out["meta"].(map[string]any)["next_cursor"].(string)
	if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/api-calls?cursor="+next, "", nil); rec.Code != 200 || f.after == nil ||
		f.after.ID != "0193b8a4-7c1e-7d2a-9f3b-0000000000d1" {
		t.Fatal("con trỏ")
	}
	if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/api-calls?result_code=http_503", "", nil); rec.Code != 200 ||
		f.filter.ResultCode != "http_503" {
		t.Fatalf("result_code trong danh mục: %d", rec.Code)
	}
	for _, q := range []string{"cursor=xyz", "page=1", "limit=101", "occurred_from=2026-12-14", "result_code=rejected",
		"result_code=http_600", "result_code=OK"} {
		if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/api-calls?"+q, "", nil); rec.Code != 400 {
			t.Fatalf("%s: %d", q, rec.Code)
		}
	}
	if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/api-calls/0193b8a4-7c1e-7d2a-9f3b-0000000000d2", "", nil); rec.Code != 200 {
		t.Fatal("chi tiết")
	}
	if rec, _ := send(mux, "GET", "/api/v1/admin/integrations/api-calls/khong-phai-uuid", "", nil); rec.Code != 404 {
		t.Fatal("id sai")
	}
}

func TestApiCallsExport(t *testing.T) {
	mux, f := newIntegrations(access.PermIntegrationLogExport)
	rec, out := send(mux, "POST", "/api/v1/admin/integrations/api-calls/export", `{"endpoint_code":"treasury"}`, nil)
	if rec.Code != 201 || out["data"].(map[string]any)["record_count"].(float64) != 2 || len(f.outbox) != 1 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	if strings.Contains(rec.Body.String(), "payload") {
		t.Fatal("kết xuất không mang nội dung thông điệp")
	}
	f.exportN = 501
	if rec, out := send(mux, "POST", "/api/v1/admin/integrations/api-calls/export", `{}`, nil); rec.Code != 422 ||
		out["error"].(map[string]any)["code"] != "EXPORT_APPROVAL_REQUIRED" {
		t.Fatalf("vượt ngưỡng: %d %s", rec.Code, rec.Body)
	}
	if rec, _ := send(mux, "POST", "/api/v1/admin/integrations/api-calls/export", `{"x":1}`, nil); rec.Code != 400 {
		t.Fatal("trường lạ")
	}
}

func TestVerboseLogging(t *testing.T) {
	mux, f := newIntegrations(access.PermIntegrationVerboseEnable)
	path := "/api/v1/admin/integrations/payment_gateway/verbose-logging"
	bad := []string{
		`{"duration_minutes":61,"reason":"gỡ lỗi","approved_by_officer_id":"` + approver + `"}`,
		`{"duration_minutes":10,"reason":" ","approved_by_officer_id":"` + approver + `"}`,
		`{"duration_minutes":10,"reason":"gỡ lỗi","approved_by_officer_id":"` + officerA + `"}`,
		`{"duration_minutes":10,"reason":"gỡ lỗi","approved_by_officer_id":"0193b8a4-7c1e-7d2a-9f3b-0000000000b3"}`,
		`{"duration_minutes":10,"reason":"gỡ lỗi","approved_by_officer_id":"0193b8a4-7c1e-7d2a-9f3b-0000000000b9"}`,
		`{"duration_minutes":10,"reason":"gỡ lỗi","approved_by_officer_id":"` + approver + `","forever":true}`,
	}
	for _, b := range bad {
		if rec, _ := send(mux, "POST", path, b, nil); rec.Code != 400 {
			t.Fatalf("%s: %d %s", b, rec.Code, rec.Body)
		}
	}
	ok := `{"duration_minutes":30,"reason":"Gỡ lỗi chữ ký webhook","approved_by_officer_id":"` + approver + `"}`
	rec, out := send(mux, "POST", path, ok, nil)
	if rec.Code != 200 || out["data"].(map[string]any)["payload_retention_days"].(float64) != 7 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	if rec, _ := send(mux, "POST", path, ok, nil); rec.Code != 409 {
		t.Fatal("đang mở")
	}
	if rec, _ := send(mux, "DELETE", path, "", nil); rec.Code != 200 {
		t.Fatal("tắt")
	}
	if rec, _ := send(mux, "DELETE", path, "", nil); rec.Code != 404 {
		t.Fatal("không có cửa sổ mở")
	}
	// Bật và tắt: mỗi lần một bản ghi kiểm toán nhạy cảm và một security.alert_raised (QT-IL3, T3.1b).
	if len(f.outbox) != 4 || !strings.Contains(string(f.outbox[0].Payload), `"is_sensitive":true`) {
		t.Fatalf("kiểm toán nhạy cảm: %d", len(f.outbox))
	}
	for i, code := range map[int]string{1: events.AlertVerboseLoggingEnabled, 3: events.AlertVerboseLoggingDisabled} {
		ev := f.outbox[i]
		if ev.EventName != events.SecurityAlertRaised || ev.AggregateID != f.outbox[i-1].AggregateID ||
			!strings.Contains(string(ev.Payload), `"alert_code":"`+code+`"`) || strings.Contains(string(ev.Payload), "Gỡ lỗi") {
			t.Fatalf("cảnh báo %d: %s %s", i, ev.EventName, ev.Payload)
		}
	}
}
