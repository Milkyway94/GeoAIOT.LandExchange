//go:build integration

package itest

import (
	"context"
	"testing"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Ba bộ lọc mới (T2.C5) trên CSDL thật: target_label khớp đúng không phân biệt hoa thường, actor_kind,
// client_ip theo địa chỉ hoặc dải (toán tử <<= của inet trên IP dạng rõ đã lưu).
func TestAuditFilterTargetLabelActorKindClientIP(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	ip := func(label, addr string) kafka.Envelope {
		return withPayload(t, event(label, "auth", "", "batch"), func(p map[string]any) { p["client_ip"] = addr })
	}
	sys := event("he-thong", "auth", "", "batch")
	sys.Actor = kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"}
	for _, ev := range []kafka.Envelope{ip("ip-a", "10.80.12.7"), ip("ip-b", "10.80.13.9"), ip("ip-c", "2001:db8::5"), sys} {
		if err := e.handler.Handle(ctx, ev); err != nil {
			t.Fatal(err)
		}
	}
	all := store.AuditScope{All: true}
	list := func(f store.AuditFilter) []store.AuditEntry {
		t.Helper()
		f.Limit = 50
		rows, _, err := e.st.ListAudit(ctx, all, f)
		if err != nil {
			t.Fatal(err)
		}
		return rows
	}
	s := func(v string) *string { return &v }
	if r := list(store.AuditFilter{TargetLabel: s("ct-gia-lap-ip-a")}); len(r) != 1 || r[0].ID != uuidFor("audit-ip-a") {
		t.Fatalf("target_label không phân biệt hoa thường: %d", len(r))
	}
	if r := list(store.AuditFilter{TargetLabel: s("CT-GIA-LAP-ip")}); len(r) != 0 {
		t.Fatal("target_label khớp đúng, không khớp tiền tố")
	}
	if r := list(store.AuditFilter{ActorKind: s("system")}); len(r) != 1 || r[0].ID != uuidFor("audit-he-thong") {
		t.Fatalf("actor_kind: %d", len(r))
	}
	for cidr, want := range map[string]int{"10.80.12.0/24": 1, "10.80.0.0/16": 2, "10.80.12.7/32": 1,
		"2001:db8::/32": 1, "10.0.0.5/32": 1, "192.168.0.0/16": 0} {
		if r := list(store.AuditFilter{ClientIP: s(cidr)}); len(r) != want {
			t.Fatalf("client_ip %s: muốn %d, được %d", cidr, want, len(r))
		}
	}
}

// Cảnh báo theo bảng docs/09 mục 9.5 (T2.C5): category, result đúng từng mã, admin_unit_code từ payload,
// phạm vi theo địa bàn và đếm trong ngày cho anomaly_alert_count.
func TestAlertCategoryAdminUnitAndCount(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	alerts := &ingest.AlertHandler{Store: e.st, Backoff: func(int) time.Duration { return 0 }, Logger: discard()}
	base := time.Date(2026, 12, 12, 9, 0, 0, 0, time.UTC)
	withUnit := func(ev kafka.Envelope, unit any) kafka.Envelope {
		return withPayload(t, ev, func(p map[string]any) { p["admin_unit_code"] = unit })
	}
	evs := []kafka.Envelope{
		alertEvent("quet", "verification_code_scanning", base),
		withUnit(alertEvent("ip", "ip_out_of_range", base.Add(time.Minute)), "31117"),
		withUnit(alertEvent("moi", "ma_moi", base.Add(2*time.Minute)), nil),
		alertEvent("hom-truoc", "second_factor_reset", base.Add(-24*time.Hour)),
	}
	for _, ev := range evs {
		if err := alerts.Handle(ctx, ev); err != nil {
			t.Fatal(err)
		}
	}
	for label, want := range map[string]string{"quet": "data_access", "ip": "auth", "moi": "auth"} {
		if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE id = $1 AND category::text = $2
			AND result = 'needs_review'`, uuidFor("alert-event-"+label), want); n != 1 {
			t.Fatalf("%s: category %s, result needs_review", label, want)
		}
	}
	scoped := store.AuditScope{AdminUnits: []string{"31117"}}
	l, _, err := e.st.ListSecurityAlerts(ctx, scoped, store.AlertFilter{Limit: 50})
	if err != nil || len(l) != 1 || l[0].AdminUnitCode == nil || *l[0].AdminUnitCode != "31117" {
		t.Fatalf("cán bộ theo phạm vi chỉ thấy cảnh báo gắn địa bàn của mình: %d %v", len(l), err)
	}
	zone, _ := time.LoadLocation("Asia/Ho_Chi_Minh")
	from := time.Date(2026, 12, 12, 0, 0, 0, 0, zone)
	if n, err := e.st.CountSecurityAlerts(ctx, store.AuditScope{All: true}, from, from.AddDate(0, 0, 1)); err != nil || n != 3 {
		t.Fatalf("đếm cảnh báo trong ngày toàn thành phố: muốn 3, được %d %v", n, err)
	}
	if n, err := e.st.CountSecurityAlerts(ctx, scoped, from, from.AddDate(0, 0, 1)); err != nil || n != 1 {
		t.Fatalf("đếm trong phạm vi: muốn 1, được %d %v", n, err)
	}
}
