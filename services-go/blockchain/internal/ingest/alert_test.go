package ingest

import (
	"context"
	"encoding/json"
	"io"
	"log/slog"
	"strings"
	"testing"
	"time"

	"github.com/jackc/pgx/v5/pgconn"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
)

func alertEnv(t *testing.T, payload map[string]any) kafka.Envelope {
	t.Helper()
	p, _ := json.Marshal(payload)
	id := officer
	return kafka.Envelope{EventID: "0190a1b2-0000-7000-8000-0000000000e1", EventName: AlertEventName, EventVersion: 2,
		OccurredAt: time.Date(2026, 12, 12, 2, 0, 0, 0, time.UTC), AggregateType: "audit_log",
		AggregateID: "0190a1b2-0000-7000-8000-0000000000a9", Actor: kafka.Actor{Kind: kafka.ActorOfficer, ID: &id, Label: "Cán bộ giả lập"},
		Payload: p}
}

func goodAlert() map[string]any {
	return map[string]any{"alert_code": "ip_out_of_range", "actor_label": "canbo.gialap",
		"client_ip_hash": strings.Repeat("0f", 32), "details": map[string]any{"so_lan": 1}}
}

func TestAlertRowFromEvent(t *testing.T) {
	st := &fakeStore{}
	h := &AlertHandler{Store: st, Backoff: func(int) time.Duration { return 0 }, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	env := alertEnv(t, goodAlert())
	if err := h.Handle(context.Background(), env); err != nil {
		t.Fatal(err)
	}
	if len(st.rows) != 1 || st.entries[0] != nil {
		t.Fatalf("một dòng audit_log, không nối chuỗi: %d", len(st.rows))
	}
	r := st.rows[0]
	if r.ID != env.EventID || *r.SourceEventID != env.EventID || r.ActionCode != "security.alert.ip_out_of_range" ||
		r.Category != "auth" || r.Result != "needs_review" || r.SourceService != "identity-service" ||
		r.ClientIP != nil || r.ActorLabel != "canbo.gialap" || *r.ActorOfficerID != officer || r.AnchorMode != "batch" {
		t.Fatalf("dòng cảnh báo sai: %+v", r)
	}
	var d map[string]any
	_ = json.Unmarshal(r.Details, &d)
	if d["severity"] != "warning" || d["client_ip_hash"] != strings.Repeat("0f", 32) || d["related_audit_log_id"] != env.AggregateID {
		t.Fatalf("details: %v", d)
	}
}

func TestAlertContractAndRetry(t *testing.T) {
	log := slog.New(slog.NewTextHandler(io.Discard, nil))
	st := &fakeStore{}
	h := &AlertHandler{Store: st, Backoff: func(int) time.Duration { return 0 }, Logger: log}
	bad := map[string]func(map[string]any){
		"thiếu details":    func(p map[string]any) { delete(p, "details") },
		"mã sai dạng":      func(p map[string]any) { p["alert_code"] = "Sai.Dang" },
		"IP dạng rõ":       func(p map[string]any) { p["client_ip_hash"] = "10.0.0.1" },
		"actor_label rỗng": func(p map[string]any) { p["actor_label"] = " " },
	}
	for name, edit := range bad {
		p := goodAlert()
		edit(p)
		if err := h.Handle(context.Background(), alertEnv(t, p)); !retry.IsPermanent(err) {
			t.Fatalf("%s: lỗi hợp đồng phải vào dead letter, được %v", name, err)
		}
	}
	v1 := alertEnv(t, goodAlert())
	v1.EventVersion = 1
	if err := h.Handle(context.Background(), v1); !retry.IsPermanent(err) {
		t.Fatal("v1 không còn hỗ trợ")
	}
	// Mã chưa có trong danh mục vẫn ghi (không bỏ cảnh báo), bên phát unknown.
	p := goodAlert()
	p["alert_code"] = "ma_moi"
	p["client_ip_hash"] = nil
	if err := h.Handle(context.Background(), alertEnv(t, p)); err != nil {
		t.Fatal(err)
	}
	if r := st.rows[len(st.rows)-1]; r.SourceService != "unknown" || !strings.Contains(r.ActionLabel, "ma_moi") {
		t.Fatalf("mã mới: %+v", r)
	}
	// Lỗi hạ tầng: thử lại tới khi được.
	st.failN = 2
	if err := h.Handle(context.Background(), alertEnv(t, goodAlert())); err != nil || st.failN != 0 {
		t.Fatalf("thử lại lỗi hạ tầng: %v", err)
	}
	// Lỗi dữ liệu (SQLSTATE 23514, dịch bằng apperr/pgerr): không thử lại.
	st.dataErr = &pgconn.PgError{Code: "23514", ConstraintName: "chk_x"}
	if err := h.Handle(context.Background(), alertEnv(t, goodAlert())); !retry.IsPermanent(err) {
		t.Fatalf("lỗi dữ liệu phải vĩnh viễn: %v", err)
	}
	st.dataErr = &pgconn.PgError{Code: "22P02"}
	if err := h.Handle(context.Background(), alertEnv(t, goodAlert())); !retry.IsPermanent(err) {
		t.Fatalf("lớp 22 (sai định dạng) phải vĩnh viễn: %v", err)
	}
}

func TestRouteByEventName(t *testing.T) {
	var got []string
	mk := func(n string) kafka.Handler {
		return func(context.Context, kafka.Envelope) error { got = append(got, n); return nil }
	}
	route := Route(map[string]kafka.Handler{EventName: mk("audit"), AlertEventName: mk("alert")})
	for _, name := range []string{EventName, AlertEventName, "security.session_revoked"} {
		if err := route(context.Background(), kafka.Envelope{EventName: name}); err != nil {
			t.Fatal(err)
		}
	}
	if strings.Join(got, ",") != "audit,alert" {
		t.Fatalf("định tuyến: %v", got)
	}
}

// Bảng danh mục docs/09 mục 9.5 (T2.C5): category, result theo từng mã; mã ngoài danh mục: auth,
// needs_review, mức warning; admin_unit_code tuỳ chọn ghi vào audit_log.admin_unit_code.
func TestAlertCategoryResultAndAdminUnit(t *testing.T) {
	st := &fakeStore{}
	h := &AlertHandler{Store: st, Backoff: func(int) time.Duration { return 0 }, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	cases := map[string]string{"verification_code_scanning": "data_access", "ip_out_of_range": "auth",
		"second_factor_reset": "auth", "ma_ngoai_danh_muc": "auth",
		"integration_verbose_logging_enabled": "config_change", "integration_verbose_logging_disabled": "config_change",
		"webhook_signature_invalid": "integration", "ledger_unknown_anchor": "integration"}
	for code, cat := range cases {
		p := goodAlert()
		p["alert_code"] = code
		env := alertEnv(t, p)
		if err := h.Handle(context.Background(), env); err != nil {
			t.Fatalf("%s: %v", code, err)
		}
		r := st.rows[len(st.rows)-1]
		if r.Category != cat || r.Result != "needs_review" || r.AdminUnitCode != nil {
			t.Fatalf("%s: category %s result %s admin_unit_code %v", code, r.Category, r.Result, r.AdminUnitCode)
		}
		if code == "ma_ngoai_danh_muc" {
			var d map[string]any
			_ = json.Unmarshal(r.Details, &d)
			if d["severity"] != "warning" || r.ActionLabel != "Cảnh báo bảo mật chưa có trong danh mục: ma_ngoai_danh_muc" {
				t.Fatalf("mã ngoài danh mục: %v %s", d, r.ActionLabel)
			}
		}
	}
	p := goodAlert()
	p["admin_unit_code"] = "31117"
	if err := h.Handle(context.Background(), alertEnv(t, p)); err != nil {
		t.Fatal(err)
	}
	if r := st.rows[len(st.rows)-1]; r.AdminUnitCode == nil || *r.AdminUnitCode != "31117" {
		t.Fatalf("admin_unit_code: %v", r.AdminUnitCode)
	}
	p["admin_unit_code"] = nil
	if err := h.Handle(context.Background(), alertEnv(t, p)); err != nil {
		t.Fatal(err)
	}
	if r := st.rows[len(st.rows)-1]; r.AdminUnitCode != nil {
		t.Fatalf("null phải là không gắn địa bàn: %v", *r.AdminUnitCode)
	}
	p["admin_unit_code"] = " "
	if err := h.Handle(context.Background(), alertEnv(t, p)); !retry.IsPermanent(err) {
		t.Fatalf("admin_unit_code rỗng là lỗi hợp đồng: %v", err)
	}
}

// Ba mã của integration-gateway (docs/09 mục 9.5, task T3.C2): nhãn, mức, category, bên phát theo bảng.
func TestAlertCatalogIntegrationGatewayCodes(t *testing.T) {
	st := &fakeStore{}
	h := &AlertHandler{Store: st, Backoff: func(int) time.Duration { return 0 }, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	cases := []struct{ code, title, severity, category string }{
		{"integration_verbose_logging_enabled", "Bật ghi nội dung thông điệp đầu nối", "warning", "config_change"},
		{"integration_verbose_logging_disabled", "Tắt ghi nội dung thông điệp đầu nối", "info", "config_change"},
		{"webhook_signature_invalid", "Webhook có chữ ký không hợp lệ", "warning", "integration"},
	}
	for _, c := range cases {
		if _, ok := SpecOf(c.code); !ok {
			t.Fatalf("%s phải có trong danh mục", c.code)
		}
		p := goodAlert()
		p["alert_code"] = c.code
		if err := h.Handle(context.Background(), alertEnv(t, p)); err != nil {
			t.Fatalf("%s: %v", c.code, err)
		}
		r := st.rows[len(st.rows)-1]
		var d map[string]any
		_ = json.Unmarshal(r.Details, &d)
		if r.ActionLabel != c.title || d["severity"] != c.severity || r.Category != c.category || r.Result != "needs_review" ||
			r.SourceService != "integration-gateway" || r.ActionCode != "security.alert."+c.code {
			t.Fatalf("%s: nhãn %q mức %v category %s bên phát %s mã %s", c.code, r.ActionLabel, d["severity"], r.Category,
				r.SourceService, r.ActionCode)
		}
	}
}

// ledger_unknown_anchor (docs/09 mục 9.5, task T5.C1): critical, integration, bên phát blockchain-service.
func TestAlertCatalogLedgerUnknownAnchor(t *testing.T) {
	s, ok := SpecOf("ledger_unknown_anchor")
	if !ok || s.Title != "Lô trên hợp đồng ghi mốc không có bản ghi tại sàn" || s.Severity != "critical" ||
		s.Producer != "blockchain-service" || s.Category != "integration" || s.Result != "needs_review" {
		t.Fatalf("danh mục ledger_unknown_anchor sai: %+v %v", s, ok)
	}
}
