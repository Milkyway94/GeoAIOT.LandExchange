package adminapi

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/jackc/pgx/v5/pgconn"

	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

const alertID = "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"

func alertRow() store.SecurityAlert {
	hash := strings.Repeat("ab", 32)
	return store.SecurityAlert{AuditEntry: store.AuditEntry{ID: alertID,
		OccurredAt: time.Date(2026, 12, 12, 3, 0, 0, 0, time.UTC), Category: "auth",
		ActionCode: "security.alert.verification_code_scanning", ActionLabel: "Dò quét mã xác minh", ActorKind: "system",
		ActorLabel: "Khách chưa đăng nhập", Result: "needs_review",
		Details: json.RawMessage(`{"severity":"warning","client_ip_hash":"` + hash + `","alert":{}}`)},
		SourceService: "blockchain-service"}
}

func alertReader() access.Context {
	c := sysAdmin()
	c.PermissionCodes = append(c.PermissionCodes, "security.alert.read")
	return c
}

func send(h *Handler, method, path, body string) *httptest.ResponseRecorder {
	mux := http.NewServeMux()
	h.Register(mux)
	rec := httptest.NewRecorder()
	req := httptest.NewRequest(method, path, strings.NewReader(body))
	req.RemoteAddr = "10.80.12.40:5555"
	mux.ServeHTTP(rec, req)
	return rec
}

func TestSecurityAlertsListAndReadLog(t *testing.T) {
	st := &fakeStore{alerts: []store.SecurityAlert{alertRow()}}
	h, fa := newHandler(t, sysAdmin(), st)
	if rec := do(h, "/api/v1/admin/audit-logs/security-alerts"); rec.Code != 403 {
		t.Fatalf("thiếu security.alert.read: 403, được %d", rec.Code)
	}
	fa.ctx = alertReader()
	rec := send(h, http.MethodGet, "/api/v1/admin/audit-logs/security-alerts?reviewed=false&severity=warning&alert_code=verification_code_scanning", "")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	a := body(t, rec)["data"].([]any)[0].(map[string]any)
	if a["alert_code"] != "verification_code_scanning" || a["severity"] != "warning" || a["review"] != nil ||
		a["title"] != "Dò quét mã xác minh" || a["source_service"] != "blockchain-service" || len(a["client_ip_hash"].(string)) != 64 {
		t.Fatalf("cảnh báo sai: %v", a)
	}
	if !st.scope.All || st.alertF.Reviewed == nil || *st.alertF.Reviewed || *st.alertF.Severity != "warning" ||
		*st.alertF.AlertCode != "verification_code_scanning" {
		t.Fatalf("phạm vi và bộ lọc: %+v %+v", st.scope, st.alertF)
	}
	if len(st.logged) != 1 {
		t.Fatalf("mỗi lần đọc cảnh báo ghi một dòng nhật ký, được %d", len(st.logged))
	}
	lg := st.logged[0]
	if lg.Category != "data_access" || lg.ActionCode != "audit.security_alert.read" || *lg.ActorOfficerID != officerID ||
		lg.ActorLabel != "Cán bộ giả lập (Quản trị hệ thống)" || lg.SourceService != "blockchain-service" || lg.LedgerRecordType != nil ||
		lg.ClientIP == nil || *lg.ClientIP != "10.80.12.40" {
		t.Fatalf("dòng ghi lần đọc sai: %+v", lg)
	}
	for q, code := range map[string]string{"severity=cao": "VALIDATION_FAILED", "reviewed=1": "VALIDATION_FAILED",
		"khac=1": "VALIDATION_UNKNOWN_FILTER", "limit=0": "VALIDATION_FAILED"} {
		if rec := do(h, "/api/v1/admin/audit-logs/security-alerts?"+q); rec.Code != 400 || errCode(t, rec) != code {
			t.Fatalf("%s: muốn 400 %s, được %d %s", q, code, rec.Code, rec.Body)
		}
	}
	// Lãnh đạo đơn vị: theo phạm vi.
	c := leader()
	c.PermissionCodes = append(c.PermissionCodes, "security.alert.read")
	fa.ctx = c
	do(h, "/api/v1/admin/audit-logs/security-alerts")
	if st.scope.All || len(st.scope.AdminUnits) != 1 || st.scope.OwnOfficerID != "" {
		t.Fatalf("lãnh đạo đơn vị chỉ trong phạm vi: %+v", st.scope)
	}
	// Ghi nhật ký lần đọc lỗi: không trả dữ liệu.
	st.logErr = errors.New("csdl ngừng")
	if rec := do(h, "/api/v1/admin/audit-logs/security-alerts"); rec.Code != 500 {
		t.Fatalf("không ghi được lần đọc thì không trả dữ liệu: %d", rec.Code)
	}
}

func TestAcknowledgeAlert(t *testing.T) {
	st := &fakeStore{alerts: []store.SecurityAlert{alertRow()}}
	h, fa := newHandler(t, alertReader(), st)
	path := "/api/v1/admin/audit-logs/security-alerts/" + alertID + "/acknowledge"
	rec := send(h, http.MethodPost, path, `{"outcome":"false_positive","note":"Kiểm thử, dữ liệu giả lập"}`)
	if rec.Code != 201 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	rv := body(t, rec)["data"].(map[string]any)["review"].(map[string]any)
	by := rv["reviewed_by"].(map[string]any)
	if rv["outcome"] != "false_positive" || by["id"] != officerID || by["full_name"] != "Cán bộ giả lập" {
		t.Fatalf("ghi nhận sai: %v", rv)
	}
	if st.ack == nil || st.ack.ReviewedBy != officerID || len(st.logged) != 1 ||
		st.logged[0].ActionCode != "audit.security_alert.acknowledge" || *st.logged[0].TargetID != alertID ||
		strings.Contains(string(st.logged[0].Details), "giả lập") {
		t.Fatalf("ghi nhận và dòng nhật ký (không chép ghi chú tự do): %+v %+v", st.ack, st.logged)
	}
	for b, field := range map[string]string{`{"outcome":"xoa","note":"x"}`: "outcome", `{"outcome":"handled","note":"  "}`: "note",
		`{"outcome":"handled","note":"x","an":true}`: "body", `{"outcome":"handled"}`: "note",
		`{"outcome":"handled","note":"` + strings.Repeat("á", 2001) + `"}`: "note"} {
		rec := send(h, http.MethodPost, path, b)
		if rec.Code != 400 || !strings.Contains(rec.Body.String(), field) {
			t.Fatalf("%s: muốn 400 trường %s, được %d %s", b, field, rec.Code, rec.Body)
		}
	}
	if rec := send(h, http.MethodPost, "/api/v1/admin/audit-logs/security-alerts/0193b8a4-7c1e-7d2a-9f3b-0000000000ff/acknowledge",
		`{"outcome":"handled","note":"x"}`); rec.Code != 404 {
		t.Fatalf("không có cảnh báo: 404, được %d", rec.Code)
	}
	st.ackErr = &pgconn.PgError{Code: "23505", ConstraintName: "uq_sar_audit"}
	if rec := send(h, http.MethodPost, path, `{"outcome":"handled","note":"x"}`); rec.Code != 409 || errCode(t, rec) != "CONFLICT_DUPLICATE" {
		t.Fatalf("ghi lần hai: 409 CONFLICT_DUPLICATE, được %d %s", rec.Code, rec.Body)
	}
	fa.ctx = sysAdmin()
	if rec := send(h, http.MethodPost, path, `{"outcome":"handled","note":"x"}`); rec.Code != 403 {
		t.Fatalf("thiếu security.alert.read: 403, được %d", rec.Code)
	}
}

func TestAuditListAnchorStatusAndReadLog(t *testing.T) {
	pendingID, plainID := "0193b8a4-7c1e-7d2a-9f3b-0000000000c2", "0193b8a4-7c1e-7d2a-9f3b-0000000000c3"
	pending := entry(pendingID)
	rid := "0193b8a4-7c1e-7d2a-9f3b-0000000000d9"
	pending.LedgerRecordID = &rid
	plain := entry(plainID)
	plain.LedgerRecordType, plain.LedgerRecordID = nil, nil
	st := &fakeStore{entries: []store.AuditEntry{entry("0193b8a4-7c1e-7d2a-9f3b-0000000000c1"), pending, plain},
		anchors: []store.AnchorDetail{primaryAnchor()}}
	h, fa := newHandler(t, leader(), st)
	rec := do(h, "/api/v1/admin/audit-logs?network=local_hash_chain&anchor_status=pending")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	if st.filter.Network == nil || *st.filter.Network != ledger.NetworkLocalHashChain || *st.filter.AnchorStatus != "pending" {
		t.Fatalf("bộ lọc network, anchor_status: %+v", st.filter)
	}
	rows := body(t, rec)["data"].([]any)
	want := []string{"anchored", "pending", "not_applicable"}
	for i, r := range rows {
		m := r.(map[string]any)
		anchor, has := m["anchor"]
		if m["anchor_status"] != want[i] || !has || (want[i] != "anchored") != (anchor == nil) {
			t.Fatalf("dòng %d: anchor_status %v anchor %v", i, m["anchor_status"], anchor)
		}
	}
	if len(st.logged) != 1 || st.logged[0].ActionCode != "audit.read" || !strings.Contains(string(st.logged[0].Details), "anchor_status") {
		t.Fatalf("đọc nhật ký phải ghi một dòng: %+v", st.logged)
	}
	fa.ctx = access.Context{OfficerID: officerID, Active: true, PermissionCodes: []string{"audit.read_own"}}
	do(h, "/api/v1/admin/audit-logs")
	if st.logged[1].ActionCode != "audit.read_own" {
		t.Fatalf("chỉ audit.read_own: %s", st.logged[1].ActionCode)
	}
	st.chain = &store.ChainRow{Seq: 1, RecordHash: []byte{1}}
	fa.ctx = leader()
	do(h, "/api/v1/admin/audit-logs/0193b8a4-7c1e-7d2a-9f3b-0000000000c1/proof")
	if last := st.logged[len(st.logged)-1]; last.ActionCode != "audit.proof.read" || *last.TargetType != "audit_log" {
		t.Fatalf("đọc bằng chứng ghi một dòng: %+v", last)
	}
}

type reporting struct {
	healthy
	n   int
	err error
}

func (r reporting) ValidatorsOnline(context.Context) (int, error) { return r.n, r.err }

func TestValidatorsOnlineOnlyFromAdapter(t *testing.T) {
	st := &fakeStore{}
	h, _ := newHandler(t, leader(), st)
	for _, tc := range []struct {
		a    reporting
		want any
	}{{reporting{healthy: healthy{ledger.NetworkLocalHashChain}, n: 3}, float64(3)},
		{reporting{healthy: healthy{ledger.NetworkLocalHashChain}, err: errors.New("rpc")}, nil}} {
		reg, err := ledger.NewRegistry(tc.a, &ledger.BesuAdapter{}, ledger.NDAChainAdapter{})
		if err != nil {
			t.Fatal(err)
		}
		h.Registry = reg
		layers := body(t, do(h, "/api/v1/admin/ledger/status"))["data"].(map[string]any)["layers"].([]any)
		if got := layers[0].(map[string]any)["validators_online"]; got != tc.want {
			t.Fatalf("validators_online: muốn %v, được %v", tc.want, got)
		}
	}
}
