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

	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/auth"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

const officerID = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"

type fakeVerifier struct{ err error }

func (f fakeVerifier) FromRequest(*http.Request) (auth.Principal, error) {
	if f.err != nil {
		return auth.Principal{}, f.err
	}
	return auth.Principal{Subject: "kc-1", SessionID: "sid-1"}, nil
}

type fakeAccess struct {
	ctx      access.Context
	err      error
	gotSub   string
	gotSid   string
	notFound bool
}

func (f *fakeAccess) OfficerAccessBySubject(_ context.Context, sub, sid string) (access.Context, error) {
	f.gotSub, f.gotSid = sub, sid
	if f.notFound {
		return access.Context{}, access.ErrOfficerNotFound
	}
	return f.ctx, f.err
}

func (f *fakeAccess) OfficerNames(_ context.Context, ids []string) (map[string]access.OfficerName, error) {
	out := map[string]access.OfficerName{}
	for _, id := range ids {
		if id == officerID {
			out[id] = access.OfficerName{FullName: "Cán bộ giả lập", UnitName: "Đơn vị giả lập"}
		}
	}
	return out, nil
}

type fakeStore struct {
	entries  []store.AuditEntry
	more     bool
	scope    store.AuditScope
	filter   store.AuditFilter
	anchors  []store.AnchorDetail
	chain    *store.ChainRow
	stats    map[ledger.Network]store.LayerStats
	unbatch  store.UnbatchedStats
	counts   store.AuditCounts
	from, to time.Time
	alerts   []store.SecurityAlert
	alertF   store.AlertFilter
	ack      *store.AlertAck
	ackErr   error
	logged   []canon.AuditRow
	logErr   error
	alertN   int64
	alertSc  *store.AuditScope
}

func (f *fakeStore) ListAudit(_ context.Context, sc store.AuditScope, fl store.AuditFilter) ([]store.AuditEntry, bool, error) {
	f.scope, f.filter = sc, fl
	return f.entries, f.more, nil
}
func (f *fakeStore) GetAudit(_ context.Context, sc store.AuditScope, id string) (store.AuditEntry, error) {
	f.scope = sc
	for _, e := range f.entries {
		if e.ID == id {
			return e, nil
		}
	}
	return store.AuditEntry{}, store.ErrNotFound
}
func (f *fakeStore) CountAudit(_ context.Context, sc store.AuditScope, from, to time.Time) (store.AuditCounts, error) {
	f.scope, f.from, f.to = sc, from, to
	return f.counts, nil
}
func (f *fakeStore) CountSecurityAlerts(_ context.Context, sc store.AuditScope, _, _ time.Time) (int64, error) {
	f.alertSc = &sc
	return f.alertN, nil
}
func (f *fakeStore) AnchorsOfRecords(context.Context, []store.RecordKey) ([]store.AnchorDetail, error) {
	return f.anchors, nil
}
func (f *fakeStore) FindChain(context.Context, ledger.RecordType, string) (*store.ChainRow, error) {
	return f.chain, nil
}
func (f *fakeStore) ListAnchors(context.Context, *ledger.Network, int, int) ([]store.AnchorDetail, int, error) {
	return f.anchors, len(f.anchors), nil
}
func (f *fakeStore) LedgerStats(context.Context) (map[ledger.Network]store.LayerStats, store.UnbatchedStats, error) {
	return f.stats, f.unbatch, nil
}

func (f *fakeStore) ListSecurityAlerts(_ context.Context, sc store.AuditScope, fl store.AlertFilter) ([]store.SecurityAlert, bool, error) {
	f.scope, f.alertF = sc, fl
	return f.alerts, false, nil
}
func (f *fakeStore) AcknowledgeAlert(_ context.Context, sc store.AuditScope, ack store.AlertAck, row canon.AuditRow) (store.SecurityAlert, error) {
	f.scope = sc
	if f.ackErr != nil {
		return store.SecurityAlert{}, f.ackErr
	}
	for _, a := range f.alerts {
		if a.ID == ack.AuditLogID {
			f.ack = &ack
			f.logged = append(f.logged, row)
			a.Review = &store.AlertReview{ReviewedBy: ack.ReviewedBy, ReviewedAt: row.OccurredAt, Outcome: ack.Outcome, Note: ack.Note}
			return a, nil
		}
	}
	return store.SecurityAlert{}, store.ErrNotFound
}
func (f *fakeStore) RecordAudit(_ context.Context, row canon.AuditRow, _ *store.ChainEntry, _ []ledger.Layer) (store.AuditOutcome, error) {
	if f.logErr != nil {
		return store.AuditOutcome{}, f.logErr
	}
	f.logged = append(f.logged, row)
	return store.AuditOutcome{}, nil
}

func leader() access.Context {
	return access.Context{OfficerID: officerID, Active: true, RoleCodes: []string{"unit_leader"},
		PermissionCodes: []string{"audit.read", "audit.read_own"}, AdminUnitCodes: []string{"31117"}, CanViewCaseContent: true}
}

func sysAdmin() access.Context {
	return access.Context{OfficerID: officerID, Active: true, RoleCodes: []string{"system_admin"},
		PermissionCodes: []string{"audit.read", "audit.read_own"}, HasUnscopedRole: true}
}

func newHandler(t *testing.T, ac access.Context, st *fakeStore) (*Handler, *fakeAccess) {
	t.Helper()
	reg, err := ledger.NewRegistry(healthy{ledger.NetworkLocalHashChain}, &ledger.BesuAdapter{}, ledger.NDAChainAdapter{})
	if err != nil {
		t.Fatal(err)
	}
	layers, _ := ledger.Layers(ledger.NetworkLocalHashChain, nil)
	fa := &fakeAccess{ctx: ac}
	return &Handler{Verifier: fakeVerifier{}, Access: fa, Store: st, Registry: reg, Layers: layers,
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Now:    func() time.Time { return time.Date(2026, 12, 13, 2, 0, 0, 0, time.UTC) }}, fa
}

type healthy struct{ n ledger.Network }

func (h healthy) Network() ledger.Network { return h.n }
func (h healthy) Submit(context.Context, ledger.Batch) (ledger.Receipt, error) {
	return ledger.Receipt{}, nil
}
func (h healthy) Verify(context.Context, ledger.Batch) error { return nil }
func (h healthy) Health(context.Context) ledger.Health       { return ledger.HealthHealthy }

func do(h *Handler, path string) *httptest.ResponseRecorder {
	mux := http.NewServeMux()
	h.Register(mux)
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, path, nil))
	return rec
}

func body(t *testing.T, rec *httptest.ResponseRecorder) map[string]any {
	t.Helper()
	var m map[string]any
	if err := json.Unmarshal(rec.Body.Bytes(), &m); err != nil {
		t.Fatalf("thân không phải JSON: %s", rec.Body.String())
	}
	return m
}

func errCode(t *testing.T, rec *httptest.ResponseRecorder) string {
	t.Helper()
	e, _ := body(t, rec)["error"].(map[string]any)
	code, _ := e["code"].(string)
	return code
}

func TestAuthAndPermission(t *testing.T) {
	st := &fakeStore{}
	h, fa := newHandler(t, leader(), st)
	h.Verifier = fakeVerifier{err: auth.ErrMissingToken}
	if rec := do(h, "/api/v1/admin/audit-logs"); rec.Code != 401 || errCode(t, rec) != "AUTH_REQUIRED" {
		t.Fatalf("thiếu token: %d %s", rec.Code, rec.Body)
	}
	h.Verifier = fakeVerifier{err: auth.ErrInvalidToken}
	if rec := do(h, "/api/v1/admin/ledger/status"); rec.Code != 401 || errCode(t, rec) != "AUTH_TOKEN_INVALID" {
		t.Fatalf("token sai: %d", rec.Code)
	}
	h.Verifier = fakeVerifier{}
	inactive := false
	fa.ctx.SessionActive = &inactive
	if rec := do(h, "/api/v1/admin/anchors"); rec.Code != 401 {
		t.Fatalf("phiên đã thu hồi phải 401, được %d", rec.Code)
	}
	if fa.gotSub != "kc-1" || fa.gotSid != "sid-1" {
		t.Fatalf("tra quyền theo sub và sid của token: %q %q", fa.gotSub, fa.gotSid)
	}
	fa.ctx = access.Context{OfficerID: officerID, Active: true, PermissionCodes: []string{"audit.read_own"}}
	for _, p := range []string{"/api/v1/admin/anchors", "/api/v1/admin/ledger/status", "/api/v1/admin/audit-logs/summary"} {
		if rec := do(h, p); rec.Code != 403 || errCode(t, rec) != "PERMISSION_DENIED" {
			t.Fatalf("%s chỉ có audit.read_own phải 403, được %d", p, rec.Code)
		}
	}
	fa.ctx = access.Context{OfficerID: officerID, Active: true}
	if rec := do(h, "/api/v1/admin/audit-logs"); rec.Code != 403 {
		t.Fatalf("không quyền nhật ký phải 403, được %d", rec.Code)
	}
	fa.notFound = true
	if rec := do(h, "/api/v1/admin/audit-logs"); rec.Code != 401 {
		t.Fatalf("không có cán bộ mang sub phải 401, được %d", rec.Code)
	}
}

func TestAuditScopeAtQueryLayer(t *testing.T) {
	st := &fakeStore{}
	h, fa := newHandler(t, leader(), st)
	do(h, "/api/v1/admin/audit-logs")
	if st.scope.All || len(st.scope.AdminUnits) != 1 || st.scope.AdminUnits[0] != "31117" || st.scope.OwnOfficerID != officerID {
		t.Fatalf("lãnh đạo đơn vị: phạm vi phường xã cộng dòng của mình: %+v", st.scope)
	}
	fa.ctx = sysAdmin()
	do(h, "/api/v1/admin/audit-logs")
	if !st.scope.All {
		t.Fatalf("quản trị hệ thống xem nhật ký toàn thành phố: %+v", st.scope)
	}
	fa.ctx = access.Context{OfficerID: officerID, Active: true, PermissionCodes: []string{"audit.read_own"}}
	do(h, "/api/v1/admin/audit-logs")
	if st.scope.All || len(st.scope.AdminUnits) != 0 || st.scope.OwnOfficerID != officerID {
		t.Fatalf("audit.read_own chỉ thấy dòng của mình: %+v", st.scope)
	}
}

func entry(id string) store.AuditEntry {
	rt, rid := "case_approval", "0193b8a4-7c1e-7d2a-9f3b-0000000000d1"
	label := "CT-GIA-LAP-01"
	return store.AuditEntry{ID: id, OccurredAt: time.Date(2026, 12, 12, 2, 0, 0, 0, time.UTC), Category: "case_decision",
		ActionCode: "case.approve", ActionLabel: "Duyệt hồ sơ", ActorKind: "officer", ActorLabel: "Cán bộ giả lập",
		TargetLabel: &label, Result: "success", Details: json.RawMessage(`{"ghi_chu":"dữ liệu giả lập"}`),
		LedgerRecordType: &rt, LedgerRecordID: &rid}
}

func primaryAnchor() store.AnchorDetail {
	seq := int64(7)
	d := store.AnchorDetail{Anchor: store.Anchor{ID: "0193b8a4-7c1e-7d2a-9f3b-0000000000b1",
		GroupID: "0193b8a4-7c1e-7d2a-9f3b-0000000000b2", Mode: ledger.ModeImmediate, Network: ledger.NetworkLocalHashChain,
		Role: ledger.RolePrimary, Status: ledger.StatusPending, MerkleRoot: []byte{0xab}, EventCount: 1,
		CrossCheck: ledger.CrossNotApplicable}, RecordType: "case_approval", RecordID: "0193b8a4-7c1e-7d2a-9f3b-0000000000d1",
		HashChainSeq: &seq}
	return d
}

func TestListAuditDTOAndCursor(t *testing.T) {
	id := "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	st := &fakeStore{entries: []store.AuditEntry{entry(id)}, more: true, anchors: []store.AnchorDetail{primaryAnchor()}}
	h, fa := newHandler(t, leader(), st)
	rec := do(h, "/api/v1/admin/audit-logs?category=case_decision,auth&result=success&limit=1")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	m := body(t, rec)
	row := m["data"].([]any)[0].(map[string]any)
	anchor, _ := row["anchor"].(map[string]any)
	if row["target_label"] != "CT-GIA-LAP-01" || anchor == nil || anchor["status"] != "pending" || anchor["tx_hash"] != nil {
		t.Fatalf("dòng nhật ký kèm lô primary đang chờ, không mã giả: %v", row)
	}
	next, _ := m["meta"].(map[string]any)["next_cursor"].(string)
	if next == "" || len(st.filter.Categories) != 2 || st.filter.Limit != 1 {
		t.Fatalf("con trỏ trang sau và bộ lọc: %v %+v", m["meta"], st.filter)
	}
	do(h, "/api/v1/admin/audit-logs?cursor="+next)
	if st.filter.After == nil || st.filter.After.ID != id {
		t.Fatalf("con trỏ phải giải lại đúng vị trí: %+v", st.filter.After)
	}
	for q, code := range map[string]string{"cursor=khong-hop-le!": "VALIDATION_INVALID_CURSOR",
		"category=khac": "VALIDATION_FAILED", "limit=101": "VALIDATION_FAILED", "target_id=abc": "VALIDATION_FAILED",
		"occurred_from=2026-12-01": "VALIDATION_FAILED", "network=khac": "VALIDATION_FAILED",
		"anchor_status=not_applicable": "VALIDATION_FAILED", "khac=1": "VALIDATION_UNKNOWN_FILTER"} {
		if rec := do(h, "/api/v1/admin/audit-logs?"+q); rec.Code != 400 || errCode(t, rec) != code {
			t.Fatalf("%s: muốn 400 %s, được %d %s", q, code, rec.Code, rec.Body)
		}
	}
	// Quản trị hệ thống nhận target_label (mã hồ sơ) nhưng không nhận details (ràng buộc 9, docs/09 mục 9.5).
	fa.ctx = sysAdmin()
	row = body(t, do(h, "/api/v1/admin/audit-logs"))["data"].([]any)[0].(map[string]any)
	if row["target_label"] != "CT-GIA-LAP-01" || len(row["details"].(map[string]any)) != 0 {
		t.Fatalf("quản trị hệ thống chỉ thấy mã hồ sơ, không thấy nội dung: %v", row)
	}
}

func TestProof(t *testing.T) {
	id := "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	st := &fakeStore{entries: []store.AuditEntry{entry(id)}}
	h, _ := newHandler(t, leader(), st)
	// Đã nối chuỗi, chưa vào lô: 200 pending, anchors rỗng, không phần tử giả (T2.C3).
	st.chain = &store.ChainRow{Seq: 7, RecordHash: []byte{0xab}}
	rec := do(h, "/api/v1/admin/audit-logs/"+id+"/proof")
	if rec.Code != 200 {
		t.Fatalf("bản ghi chưa vào lô: 200 pending, được %d %s", rec.Code, rec.Body)
	}
	d := body(t, rec)["data"].(map[string]any)
	if d["anchor_status"] != "pending" || len(d["anchors"].([]any)) != 0 || d["hash_chain_seq"] != float64(7) ||
		d["record_hash"] != "ab" || d["primary_network"] != "local_hash_chain" || d["anchor_group_id"] != nil {
		t.Fatalf("bằng chứng chờ ghi mốc sai: %v", d)
	}
	st.chain = nil
	if rec := do(h, "/api/v1/admin/audit-logs/0193b8a4-7c1e-7d2a-9f3b-0000000000ff/proof"); rec.Code != 404 {
		t.Fatalf("ngoài phạm vi hoặc không có: 404, được %d", rec.Code)
	}
	if rec := do(h, "/api/v1/admin/audit-logs/abc/proof"); rec.Code != 400 {
		t.Fatalf("id sai dạng: 400, được %d", rec.Code)
	}
	st.chain = &store.ChainRow{Seq: 7, RecordHash: []byte{0xab}}
	st.anchors = []store.AnchorDetail{primaryAnchor()}
	rec = do(h, "/api/v1/admin/audit-logs/"+id+"/proof")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	d = body(t, rec)["data"].(map[string]any)
	a := d["anchors"].([]any)[0].(map[string]any)
	if d["anchor_status"] != "anchored" || d["record_hash"] != "ab" || d["primary_network"] != "local_hash_chain" || d["record_type"] != "case_approval" ||
		a["leaf_index"] != float64(0) || len(a["merkle_proof"].([]any)) != 0 || a["hash_chain_seq"] != float64(7) {
		t.Fatalf("bằng chứng sai: %v", d)
	}
	noLedger := entry(id)
	noLedger.LedgerRecordType, noLedger.LedgerRecordID = nil, nil
	st.entries = []store.AuditEntry{noLedger}
	if rec := do(h, "/api/v1/admin/audit-logs/"+id+"/proof"); rec.Code != 404 || errCode(t, rec) != "LEDGER_RECORD_NOT_APPLICABLE" {
		t.Fatalf("hành động không ghi mốc: 404 LEDGER_RECORD_NOT_APPLICABLE, được %d %s", rec.Code, rec.Body)
	}
}

func TestLedgerStatusAndAnchors(t *testing.T) {
	old := time.Date(2026, 12, 12, 1, 0, 0, 0, time.UTC)
	st := &fakeStore{stats: map[ledger.Network]store.LayerStats{ledger.NetworkLocalHashChain: {PendingRecords: 2},
		ledger.NetworkBesu: {PendingRecords: 5}}, unbatch: store.UnbatchedStats{Records: 3, Oldest: &old},
		anchors: []store.AnchorDetail{primaryAnchor()}}
	h, _ := newHandler(t, leader(), st)
	rec := do(h, "/api/v1/admin/ledger/status")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	d := body(t, rec)["data"].(map[string]any)
	layers := d["layers"].([]any)
	if d["primary_network"] != "local_hash_chain" || d["secondary_network"] != nil || d["phase_label"] != "Phase 1" || len(layers) != 3 {
		t.Fatalf("trạng thái sổ cái: %v", d)
	}
	byNet := map[string]map[string]any{}
	for _, l := range layers {
		m := l.(map[string]any)
		byNet[m["network"].(string)] = m
	}
	local, besu := byNet["local_hash_chain"], byNet["besu"]
	if local["role"] != "primary" || local["status"] != "healthy" || local["consensus"] != nil ||
		local["validator_count"] != nil || local["pending_count"] != float64(5) || local["chain_id"] != nil {
		t.Fatalf("lớp 1: không hiển thị đồng thuận, chờ = lô chưa xác nhận + chưa vào lô: %v", local)
	}
	if v, ok := local["validators_online"]; !ok || v != nil {
		t.Fatalf("lớp 1 không có validator: validators_online null, được %v", local)
	}
	if besu["role"] != nil || besu["status"] != "not_connected" || besu["pending_count"] != float64(0) || besu["consensus"] != nil ||
		besu["validators_online"] != nil {
		t.Fatalf("lớp chưa có vai trò: role null, not_connected, chờ 0 (QT-AL2): %v", besu)
	}
	rec = do(h, "/api/v1/admin/anchors?network=local_hash_chain&page_size=10")
	m := body(t, rec)
	meta := m["meta"].(map[string]any)
	if rec.Code != 200 || meta["primary_network"] != "local_hash_chain" ||
		meta["pending_by_network"].(map[string]any)["local_hash_chain"] != float64(5) || meta["total_items"] != float64(1) {
		t.Fatalf("danh sách lô: %d %v", rec.Code, m)
	}
	if rec := do(h, "/api/v1/admin/anchors?network=khac"); rec.Code != 400 {
		t.Fatalf("lớp sai: 400, được %d", rec.Code)
	}
	if !strings.Contains(do(h, "/api/v1/admin/anchors").Body.String(), `"anchor_role":"primary"`) {
		t.Fatal("lô phải có anchor_role")
	}
}

func TestSummaryDayInHoChiMinh(t *testing.T) {
	st := &fakeStore{counts: store.AuditCounts{Events: 9, FailedLogins: 2, Sensitive: 1}}
	h, _ := newHandler(t, leader(), st)
	rec := do(h, "/api/v1/admin/audit-logs/summary")
	d := body(t, rec)["data"].(map[string]any)
	if rec.Code != 200 || d["day"] != "2026-12-13" || d["event_count"] != float64(9) || d["anomaly_alert_count"] != nil {
		t.Fatalf("tóm tắt: %d %v", rec.Code, d)
	}
	if st.from.UTC() != time.Date(2026, 12, 12, 17, 0, 0, 0, time.UTC) || st.to.Sub(st.from) != 24*time.Hour {
		t.Fatalf("ngày theo giờ +07: %v %v", st.from, st.to)
	}
	if st.scope.OwnOfficerID != "" {
		t.Fatal("tóm tắt chỉ theo audit.read, không gộp dòng của mình")
	}
	if rec := do(h, "/api/v1/admin/audit-logs/summary?day=13-12-2026"); rec.Code != 400 {
		t.Fatalf("ngày sai dạng: 400, được %d", rec.Code)
	}
}
