package adminapi

import (
	"encoding/json"
	"net/http"
	"testing"

	"gddd-cantho/services-go/blockchain/internal/store"
)

// Ba bộ lọc mới của GET /admin/audit-logs (T2.C5): target_label, actor_kind, client_ip (địa chỉ hoặc CIDR).
func TestAuditFilterTargetLabelActorKindClientIP(t *testing.T) {
	st := &fakeStore{}
	h, _ := newHandler(t, sysAdmin(), st)
	rec := do(h, "/api/v1/admin/audit-logs?target_label=HS-2026-0001&actor_kind=officer&client_ip=10.80.12.7/24")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	f := st.filter
	if f.TargetLabel == nil || *f.TargetLabel != "HS-2026-0001" || f.ActorKind == nil || *f.ActorKind != "officer" ||
		f.ClientIP == nil || *f.ClientIP != "10.80.12.0/24" {
		t.Fatalf("bộ lọc: %+v", f)
	}
	// Giá trị lọc ghi vào details của dòng ghi lần đọc.
	var d map[string]map[string]string
	_ = json.Unmarshal(st.logged[0].Details, &d)
	if d["filters"]["client_ip"] != "10.80.12.7/24" || d["filters"]["target_label"] != "HS-2026-0001" {
		t.Fatalf("details dòng đọc: %v", d)
	}
	for in, want := range map[string]string{"10.80.12.40": "10.80.12.40/32", "2001:db8::1": "2001:db8::1/128",
		"2001:db8::1/32": "2001:db8::/32"} {
		if rec := do(h, "/api/v1/admin/audit-logs?client_ip="+in); rec.Code != 200 || *st.filter.ClientIP != want {
			t.Fatalf("%s: muốn %s, được %d %v", in, want, rec.Code, st.filter.ClientIP)
		}
	}
	for _, q := range []string{"client_ip=10.80.12", "client_ip=10.80.12.0/33", "client_ip=fe80::1%25eth0",
		"actor_kind=robot"} {
		if rec := do(h, "/api/v1/admin/audit-logs?"+q); rec.Code != 400 || errCode(t, rec) != "VALIDATION_FAILED" {
			t.Fatalf("%s: muốn 400 VALIDATION_FAILED, được %d %s", q, rec.Code, rec.Body)
		}
	}
}

// Che details theo nhóm với người gọi không có can_view_case_content (docs/09 mục 9.5, T2.C5).
func TestDetailsMaskedByCategory(t *testing.T) {
	auditLog := "audit_log"
	parcel := "land_parcel"
	mk := func(id, cat string, target *string) store.AuditEntry {
		return store.AuditEntry{ID: id, Category: cat, ActionCode: "x", Result: "success", TargetType: target,
			Details: json.RawMessage(`{"k":"v"}`)}
	}
	entries := []store.AuditEntry{
		mk("auth", "auth", nil), mk("perm", "permission_change", nil), mk("conf", "config_change", nil),
		mk("intg", "integration", nil), mk("read", "data_access", &auditLog), mk("dacc", "data_access", &parcel),
		mk("dacn", "data_access", nil), mk("case", "case_decision", nil), mk("edit", "data_edit", nil),
		mk("expo", "export", nil),
	}
	visible := map[string]bool{"auth": true, "perm": true, "conf": true, "intg": true, "read": true}
	st := &fakeStore{entries: entries}
	h, fa := newHandler(t, sysAdmin(), st)
	check := func(canView bool) {
		t.Helper()
		rec := do(h, "/api/v1/admin/audit-logs")
		if rec.Code != 200 {
			t.Fatalf("%d %s", rec.Code, rec.Body)
		}
		for _, it := range body(t, rec)["data"].([]any) {
			m := it.(map[string]any)
			got := len(m["details"].(map[string]any)) > 0
			want := canView || visible[m["id"].(string)]
			if got != want {
				t.Fatalf("xem nội dung %v, dòng %s: details hiện %v, muốn %v", canView, m["id"], got, want)
			}
		}
	}
	check(false)
	ac := sysAdmin()
	ac.CanViewCaseContent = true
	fa.ctx = ac
	check(true)
}

// Dòng ghi lần đọc nhật ký mang target_type audit_log (docs/09 mục 9.5, nhóm "Đọc nhật ký").
func TestReadRowTargetTypeAuditLog(t *testing.T) {
	st := &fakeStore{}
	h, _ := newHandler(t, sysAdmin(), st)
	if rec := do(h, "/api/v1/admin/audit-logs"); rec.Code != 200 {
		t.Fatalf("%d", rec.Code)
	}
	lg := st.logged[0]
	if lg.ActionCode != "audit.read" || lg.Category != "data_access" || lg.TargetType == nil ||
		*lg.TargetType != "audit_log" || lg.TargetID != nil {
		t.Fatalf("dòng đọc: %+v", lg)
	}
}

// anomaly_alert_count: đếm cảnh báo trong ngày theo phạm vi cảnh báo; null khi không có security.alert.read.
func TestSummaryAnomalyAlertCount(t *testing.T) {
	st := &fakeStore{alertN: 4}
	ac := leader()
	ac.PermissionCodes = append(ac.PermissionCodes, "security.alert.read")
	h, fa := newHandler(t, ac, st)
	rec := do(h, "/api/v1/admin/audit-logs/summary?day=2026-12-10")
	d := body(t, rec)["data"].(map[string]any)
	if rec.Code != 200 || d["anomaly_alert_count"] != float64(4) {
		t.Fatalf("%d %v", rec.Code, d)
	}
	if st.alertSc == nil || st.alertSc.All || len(st.alertSc.AdminUnits) != 1 || st.alertSc.AdminUnits[0] != "31117" ||
		st.alertSc.OwnOfficerID != "" {
		t.Fatalf("phạm vi cảnh báo: %+v", st.alertSc)
	}
	st.alertSc = nil
	fa.ctx = leader()
	rec = do(h, "/api/v1/admin/audit-logs/summary")
	if d := body(t, rec)["data"].(map[string]any); d["anomaly_alert_count"] != nil || st.alertSc != nil {
		t.Fatalf("không có security.alert.read: null, được %v", d["anomaly_alert_count"])
	}
}

// SecurityAlert trả admin_unit_code (T2.C5).
func TestSecurityAlertAdminUnitCode(t *testing.T) {
	a := alertRow()
	unit := "31117"
	a.AdminUnitCode = &unit
	st := &fakeStore{alerts: []store.SecurityAlert{a, alertRow()}}
	h, _ := newHandler(t, alertReader(), st)
	rec := send(h, http.MethodGet, "/api/v1/admin/audit-logs/security-alerts", "")
	if rec.Code != 200 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	data := body(t, rec)["data"].([]any)
	first, second := data[0].(map[string]any), data[1].(map[string]any)
	if first["admin_unit_code"] != "31117" {
		t.Fatalf("admin_unit_code: %v", first)
	}
	if v, ok := second["admin_unit_code"]; !ok || v != nil {
		t.Fatalf("không gắn địa bàn: trường có mặt, giá trị null; được %v %v", ok, v)
	}
}
