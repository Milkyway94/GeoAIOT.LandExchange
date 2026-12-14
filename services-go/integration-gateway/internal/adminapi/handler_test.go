package adminapi

import (
	"context"
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/auth"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/idempotency"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

const (
	officerA = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"
	errID    = "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"
)

type fakeVerifier struct{}

func (fakeVerifier) FromRequest(r *http.Request) (auth.Principal, error) {
	switch r.Header.Get("Authorization") {
	case "":
		return auth.Principal{}, auth.ErrMissingToken
	case "Bearer ok":
		return auth.Principal{Subject: "kc-a1", SessionID: "sid-1", Name: "Cán bộ A"}, nil
	default:
		return auth.Principal{}, auth.ErrInvalidToken
	}
}

type fakeAccess struct {
	ctx access.Context
	err error
}

// OfficerAccess chỉ nhận sub, sid của token giả "ok" (tra theo sub, không theo officer.id).
func (f fakeAccess) OfficerAccess(_ context.Context, subject, sid string) (access.Context, error) {
	if f.err != nil {
		return access.Context{}, f.err
	}
	if subject != "kc-a1" || sid != "sid-1" {
		return access.Context{}, access.ErrOfficerNotFound
	}
	return f.ctx, nil
}

type memIdem struct {
	mu sync.Mutex
	m  map[string]struct {
		hash string
		res  *idempotency.Stored
	}
}

func (m *memIdem) Begin(_ context.Context, scope, key, hash string) (*idempotency.Stored, error) {
	m.mu.Lock()
	defer m.mu.Unlock()
	k := scope + key
	if v, ok := m.m[k]; ok {
		switch {
		case v.hash != hash:
			return nil, idempotency.ErrReused
		case v.res == nil:
			return nil, idempotency.ErrInProgress
		}
		return v.res, nil
	}
	m.m[k] = struct {
		hash string
		res  *idempotency.Stored
	}{hash: hash}
	return nil, nil
}

func (m *memIdem) Complete(_ context.Context, scope, key, hash string, res idempotency.Stored) error {
	m.mu.Lock()
	defer m.mu.Unlock()
	m.m[scope+key] = struct {
		hash string
		res  *idempotency.Stored
	}{hash, &res}
	return nil
}

func (m *memIdem) Abort(_ context.Context, scope, key string) error {
	m.mu.Lock()
	defer m.mu.Unlock()
	delete(m.m, scope+key)
	return nil
}

type fakeStore struct {
	row     store.SyncError
	outbox  []events.Outbox
	jobs    int
	lastSc  store.Scope
	lastFil store.SyncErrorFilter
}

func (f *fakeStore) ListSyncErrors(_ context.Context, sc store.Scope, fl store.SyncErrorFilter, hook store.ReadHook) ([]store.SyncError, int, error) {
	f.lastSc, f.lastFil = sc, fl
	rows := []store.SyncError{f.row}
	if hook != nil {
		evs, err := hook(rows)
		if err != nil {
			return nil, 0, err
		}
		f.outbox = append(f.outbox, evs...)
	}
	return rows, 1, nil
}

func (f *fakeStore) GetSyncError(_ context.Context, _ store.Scope, id string, _ store.ReadHook) (store.SyncError, error) {
	if id != f.row.ID {
		return store.SyncError{}, store.ErrNotFound
	}
	return f.row, nil
}

func (f *fakeStore) ResolveSyncError(_ context.Context, sc store.Scope, id string, at time.Time, decide store.Decider, audit store.AuditBuilder) (store.SyncError, error) {
	if id != f.row.ID {
		return store.SyncError{}, store.ErrNotFound
	}
	r, err := decide(f.row)
	if err != nil {
		return store.SyncError{}, err
	}
	u := f.row
	u.Status, u.ResolutionAction, u.ResolutionNote, u.ResolvedBy = r.Status, &r.Action, &r.Note, &sc.OfficerID
	u.ResolutionAuditLogID = &r.AuditLogID
	u.Version++
	u.ResolvedAt = &at
	evs, err := audit(u)
	if err != nil {
		return store.SyncError{}, err
	}
	f.outbox = append(f.outbox, evs...)
	f.row = u
	return u, nil
}

func (f *fakeStore) ListSyncJobs(context.Context, store.Scope, int, int) ([]store.SyncJob, int, error) {
	return nil, 0, nil
}

func (f *fakeStore) EnqueueManualJob(_ context.Context, sc store.Scope, endpoint, jobType string,
	audit func(store.ManualJobResult) ([]events.Outbox, error)) (store.ManualJobResult, error) {
	f.jobs++
	res := store.ManualJobResult{Job: store.SyncJob{ID: "j1", EndpointCode: endpoint, JobType: jobType,
		TriggerKind: "manual", TriggeredBy: &sc.OfficerID, Status: "queued", CreatedAt: time.Now(), Version: 1}, Created: true}
	evs, err := audit(res)
	if err != nil {
		return store.ManualJobResult{}, err
	}
	f.outbox = append(f.outbox, evs...)
	return res, nil
}

func newTest(perms ...string) (*Handler, *fakeStore, http.Handler) {
	pid := "0193b8a4-7c1e-7d2a-9f3b-0000000000f1"
	ilisID := "ILIS-KT-1"
	fs := &fakeStore{row: store.SyncError{ID: errID, EndpointCode: "ilis", ErrorCode: "e_mismatch_owner", Status: "open",
		ParcelID: &pid, IlisParcelID: &ilisID, AdminUnitCode: "92TA", CandidateCodes: []string{},
		PlatformValue: map[string]any{"owners": []any{"x"}},
		ExternalValue: map[string]any{"land_users": []any{"y"}}, Version: 1}}
	h := &Handler{Verifier: fakeVerifier{}, Store: fs,
		Access: fakeAccess{ctx: access.Context{OfficerID: officerA, Active: true, RoleCodes: []string{"verification_officer"},
			PermissionCodes: perms, AdminUnitCodes: []string{"92TA"}, CanViewCaseContent: true, AllowPersonalData: true}},
		Idempotency: &memIdem{m: map[string]struct {
			hash string
			res  *idempotency.Stored
		}{}},
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	mux := http.NewServeMux()
	h.Register(mux)
	return h, fs, mux
}

func do(t *testing.T, mux http.Handler, method, path, token, body string, hdr map[string]string) (*httptest.ResponseRecorder, map[string]any) {
	t.Helper()
	req := httptest.NewRequest(method, path, strings.NewReader(body))
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	for k, v := range hdr {
		req.Header.Set(k, v)
	}
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, req)
	var out map[string]any
	_ = json.Unmarshal(rec.Body.Bytes(), &out)
	return rec, out
}

func errCode(m map[string]any) string {
	e, _ := m["error"].(map[string]any)
	s, _ := e["code"].(string)
	return s
}

func TestAuthAndPermission(t *testing.T) {
	_, _, mux := newTest(access.PermSyncResolve)
	for _, tc := range []struct {
		token, path, want string
		status            int
	}{
		{"", "/api/v1/admin/sync-errors", "AUTH_REQUIRED", 401},
		{"sai", "/api/v1/admin/sync-errors", "AUTH_TOKEN_INVALID", 401},
		{"ok", "/api/v1/admin/sync-jobs", "PERMISSION_DENIED", 403},
		{"ok", "/api/v1/admin/sync-errors?bbox=1", "VALIDATION_UNKNOWN_FILTER", 400},
		{"ok", "/api/v1/admin/sync-errors?error_code=e_x", "VALIDATION_FAILED", 400},
		{"ok", "/api/v1/admin/sync-errors?page_size=101", "VALIDATION_FAILED", 400},
		{"ok", "/api/v1/admin/sync-errors/" + officerA, "NOT_FOUND", 404},
		{"ok", "/api/v1/admin/sync-errors/abc", "VALIDATION_FAILED", 400},
	} {
		rec, body := do(t, mux, "GET", tc.path, tc.token, "", nil)
		if rec.Code != tc.status || errCode(body) != tc.want {
			t.Errorf("%s %q: %d %s", tc.path, tc.token, rec.Code, rec.Body.String())
		}
	}
}

func TestInactiveAccountDenied(t *testing.T) {
	h, _, mux := newTest(access.PermSyncResolve)
	h.Access = fakeAccess{ctx: access.FromResponse(nil)}
	rec, body := do(t, mux, "GET", "/api/v1/admin/sync-errors", "ok", "", nil)
	if rec.Code != 403 || errCode(body) != "PERMISSION_DENIED" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
}

// Tra cán bộ theo sub; không có cán bộ hoặc phiên (sid) hết hiệu lực trả 401 (CC-106, QT-SS7).
func TestSubjectLookupAndSession(t *testing.T) {
	h, _, mux := newTest(access.PermSyncResolve)
	rec, _ := do(t, mux, "GET", "/api/v1/admin/sync-errors", "ok", "", nil)
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	for _, e := range []error{access.ErrSessionInactive, access.ErrOfficerNotFound} {
		h.Access = fakeAccess{err: e}
		rec, body := do(t, mux, "GET", "/api/v1/admin/sync-errors", "ok", "", nil)
		if rec.Code != 401 || errCode(body) != "AUTH_TOKEN_INVALID" {
			t.Fatalf("%v: %d %s", e, rec.Code, rec.Body.String())
		}
	}
}

func TestListRedactsPersonalDataWithoutPermission(t *testing.T) {
	h, fs, mux := newTest(access.PermSyncResolve)
	rec, body := do(t, mux, "GET", "/api/v1/admin/sync-errors?status=open,investigating&error_code=e_mismatch_owner", "ok", "", nil)
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	item := body["data"].([]any)[0].(map[string]any)
	if item["platform_value"] == nil || len(fs.outbox) != 1 || fs.outbox[0].ActorKind != "officer" {
		t.Fatalf("được xem dữ liệu cá nhân phải ghi một lượt đọc: %v %d", item, len(fs.outbox))
	}
	if len(fs.lastFil.Statuses) != 2 || fs.lastSc.OfficerID != officerA || fs.lastSc.AdminUnitCodes[0] != "92TA" {
		t.Fatalf("bộ lọc, phạm vi: %+v %+v", fs.lastFil, fs.lastSc)
	}
	ac := h.Access.(fakeAccess).ctx
	ac.AllowPersonalData = false
	h.Access = fakeAccess{ctx: ac}
	_, body = do(t, mux, "GET", "/api/v1/admin/sync-errors", "ok", "", nil)
	item = body["data"].([]any)[0].(map[string]any)
	if item["platform_value"] != nil || item["external_value"] != nil || len(fs.outbox) != 1 {
		t.Fatalf("AC-003: phải che giá trị đối chiếu: %v", item)
	}
	if v, ok := item["resolved_by"]; !ok || v != nil {
		t.Fatal("resolved_by chưa có người quyết định thì null")
	}
	if item["admin_unit_code"] != "92TA" || item["ilis_parcel_id"] != "ILIS-KT-1" || item["parcel_id"] == nil {
		t.Fatalf("cột mới của SyncError (T2.C2): %v", item)
	}
}

func TestResolve(t *testing.T) {
	_, fs, mux := newTest(access.PermSyncResolve)
	path := "/api/v1/admin/sync-errors/" + errID + "/resolve"
	rec, body := do(t, mux, "POST", path, "ok", `{"resolution_action":"confirm_external","resolution_note":"ngắn"}`, nil)
	if rec.Code != 400 || errCode(body) != "VALIDATION_FAILED" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	rec, _ = do(t, mux, "POST", path, "ok", `không phải json`, nil)
	if rec.Code != 400 {
		t.Fatalf("%d", rec.Code)
	}
	rec, body = do(t, mux, "POST", path, "ok",
		`{"resolution_action":"confirm_external","resolution_note":"Đã đối chiếu văn bản thừa kế.","unlock_parcel":true}`, nil)
	if rec.Code != 200 || body["data"].(map[string]any)["status"] != "resolved" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	if len(fs.outbox) != 2 || fs.outbox[1].EventName != events.SyncErrorResolved {
		t.Fatalf("muốn audit.entry_recorded và sync.error_resolved, được %d", len(fs.outbox))
	}
	var r map[string]any
	if err := json.Unmarshal(fs.outbox[1].Payload, &r); err != nil {
		t.Fatal(err)
	}
	if r["sync_error_id"] != errID || r["resolution_action"] != "confirm_external" || r["unlock_parcel"] != true ||
		r["ilis_parcel_id"] != "ILIS-KT-1" || r["admin_unit_code"] != nil || fs.outbox[1].ActorKind != "officer" ||
		*fs.outbox[1].ActorID != officerA {
		t.Fatalf("sync.error_resolved: %v", r)
	}
	if d := body["data"].(map[string]any); d["resolved_at"] == nil {
		t.Fatalf("resolved_at: %v", d)
	}
	var p map[string]any
	if err := json.Unmarshal(fs.outbox[0].Payload, &p); err != nil {
		t.Fatal(err)
	}
	lr, _ := p["ledger_record"].(map[string]any)
	if p["action_code"] != "sync_error.resolve" || lr["record_type"] != "sync_error_resolution" ||
		len(lr["record_hash"].(string)) != 64 || p["session_id"] != "sid-1" || p["actor_role_code"] != "verification_officer" ||
		*fs.outbox[0].ActorID != officerA {
		t.Fatalf("kiểm toán sai: %v", p)
	}
	// QT-I9: khoá ghi mốc là id dòng nhật ký quyết định = aggregate_id = resolution_audit_log_id, khác id bản ghi lỗi.
	logID := body["data"].(map[string]any)["resolution_audit_log_id"]
	if logID == nil || logID != fs.outbox[0].AggregateID || lr["record_id"] != logID || logID == errID ||
		lr["source_table"] != "sync_error_queue" || fs.row.ResolutionAuditLogID == nil || *fs.row.ResolutionAuditLogID != logID {
		t.Fatalf("khoá ghi mốc QT-I9: %v %s %v", logID, fs.outbox[0].AggregateID, lr)
	}
	rec, body = do(t, mux, "POST", path, "ok", `{"resolution_action":"no_action","resolution_note":"Đã đối chiếu văn bản thừa kế."}`, nil)
	if rec.Code != 409 || errCode(body) != "CONFLICT_STALE_VERSION" {
		t.Fatalf("đã xử lý phải 409: %d %s", rec.Code, rec.Body.String())
	}
	rec, body = do(t, mux, "POST", "/api/v1/admin/sync-errors/"+officerA+"/resolve", "ok",
		`{"resolution_action":"no_action","resolution_note":"Đã đối chiếu văn bản thừa kế."}`, nil)
	if rec.Code != 404 || errCode(body) != "NOT_FOUND" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
}

func TestTriggerIdempotency(t *testing.T) {
	_, fs, mux := newTest(access.PermSyncTrigger)
	body := `{"endpoint_code":"ilis","job_type":"ilis_delta"}`
	rec, b := do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", body, nil)
	if rec.Code != 400 || errCode(b) != "IDEMPOTENCY_KEY_REQUIRED" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	key := map[string]string{"Idempotency-Key": "0193b8a4-7c1e-7d2a-9f3b-00000000k001"}
	rec, b = do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", `{"endpoint_code":"treasury","job_type":"treasury_reconcile"}`, key)
	if rec.Code != 400 || errCode(b) != "VALIDATION_FAILED" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	for _, bad := range []string{`{"endpoint_code":"ilis","job_type":"ilis_delta","extra":1}`,
		`{"endpoint_code":"ilis","job_type":"ilis_x"}`, `{"job_type":"ilis_delta"}`, `[]`} {
		rec, b = do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", bad, key)
		if rec.Code != 400 || errCode(b) != "VALIDATION_FAILED" {
			t.Fatalf("SyncJobCreate %s: %d %s", bad, rec.Code, rec.Body.String())
		}
	}
	rec, b = do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", body, key)
	if rec.Code != 201 || b["data"].(map[string]any)["trigger_kind"] != "manual" || fs.jobs != 1 || len(fs.outbox) != 1 {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
	rec, _ = do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", body, key)
	if rec.Code != 200 || rec.Header().Get("Idempotent-Replay") != "true" || fs.jobs != 1 {
		t.Fatalf("phát lại: %d %s", rec.Code, rec.Body.String())
	}
	rec, b = do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", `{"endpoint_code":"ilis","job_type":"ilis_full"}`, key)
	if rec.Code != 409 || errCode(b) != "IDEMPOTENCY_KEY_REUSED" {
		t.Fatalf("%d %s", rec.Code, rec.Body.String())
	}
}
