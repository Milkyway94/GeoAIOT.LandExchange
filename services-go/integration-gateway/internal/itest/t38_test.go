//go:build integration

package itest

// Task T3.8 trên PostgreSQL thật: success_rate_24h từng đầu nối (QT-IL10), result_code ngoài danh mục bị chặn trước
// khi ghi, và tự tắt cửa sổ ghi tạm hết hạn kèm kiểm toán config_change và cảnh báo
// integration_verbose_logging_disabled (QT-IL2, QT-IL3, docs/09 mục 9.5).

import (
	"context"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

func TestT38SuccessRatePerEndpointAndResultCodeCatalog(t *testing.T) {
	resetT31(t)
	ctx := context.Background()
	st := openStore(t)
	sc := store.Scope{OfficerID: officerX, RoleCodes: []string{"system_admin"}, CityWide: true}
	now := time.Now()
	calls := []store.InboundCall{
		{ResultCode: "ok", HTTPStatus: 201}, {ResultCode: "ok", HTTPStatus: 201}, {ResultCode: "duplicate", HTTPStatus: 200},
		{ResultCode: "signature_invalid", ErrorClass: "auth", HTTPStatus: 401},
	}
	for i, c := range calls {
		c.Endpoint, c.Operation, c.PathMasked, c.At = "notary", "webhook", "/api/v1/webhooks/notary", now.Add(-time.Duration(i)*time.Minute)
		if err := st.RecordInbound(ctx, c); err != nil {
			t.Fatal(err)
		}
	}
	bad := store.InboundCall{Endpoint: "notary", Operation: "webhook", PathMasked: "/api/v1/webhooks/notary", ResultCode: "rejected",
		HTTPStatus: 400, At: now}
	if err := st.RecordInbound(ctx, bad); err == nil {
		t.Fatal("result_code ngoài danh mục QT-IL10 phải bị chặn")
	}
	eps, meta, err := st.ListEndpoints(ctx, sc, now)
	if err != nil {
		t.Fatal(err)
	}
	for _, e := range eps {
		switch e.Code {
		case "notary":
			if e.Calls24h != 4 || e.SuccessRate24h == nil || *e.SuccessRate24h != 75 || e.Rejected24h != 1 {
				t.Fatalf("notary: calls %d rate %v rejected %d", e.Calls24h, e.SuccessRate24h, e.Rejected24h)
			}
		default:
			if e.Calls24h != 0 || e.SuccessRate24h != nil {
				t.Fatalf("%s không có lần gọi: rate phải null, được %v", e.Code, e.SuccessRate24h)
			}
		}
	}
	if meta.SuccessRate24h == nil || *meta.SuccessRate24h != 75 {
		t.Fatalf("meta.success_rate_24h cùng cách tính: %v", meta.SuccessRate24h)
	}
	one, err := st.GetEndpoint(ctx, sc, "notary")
	if err != nil || one.SuccessRate24h == nil || *one.SuccessRate24h != 75 {
		t.Fatalf("GetEndpoint: %v %v", err, one.SuccessRate24h)
	}
}

func TestT38ExpireVerboseWindowsEmitsAuditAndAlert(t *testing.T) {
	resetT31(t)
	ctx := context.Background()
	st := openStore(t)
	sc := store.Scope{OfficerID: officerX, RoleCodes: []string{"system_admin"}, CityWide: true}
	now := time.Now()
	noAudit := func(store.VerboseWindow) ([]events.Outbox, error) { return nil, nil }
	w := store.VerboseWindow{EndpointCode: "tax", EnabledByOfficerID: officerX, ApprovedByOfficerID: officerY,
		Reason: "Gỡ lỗi tờ khai (kiểm thử)", DurationMinutes: 1}
	opened, err := st.OpenVerboseWindow(ctx, sc, w, now.Add(-5*time.Minute), noAudit)
	if err != nil {
		t.Fatal(err)
	}
	long := w
	long.EndpointCode, long.DurationMinutes = "notary", 60
	if _, err := st.OpenVerboseWindow(ctx, sc, long, now, noAudit); err != nil {
		t.Fatal(err)
	}
	n, err := st.ExpireVerboseWindows(ctx, now)
	if err != nil || n != 1 {
		t.Fatalf("chỉ cửa sổ đã hết hạn được đóng: %v %d", err, n)
	}
	if c := count(t, `SELECT count(*) FROM land_parcel.integration_verbose_window WHERE id = $1 AND disabled_at = expires_at
		AND disabled_by_officer_id IS NULL`, opened.ID); c != 1 {
		t.Fatal("cửa sổ hết hạn: disabled_at = expires_at, người tắt rỗng (hệ thống)")
	}
	if c := count(t, `SELECT count(*) FROM land_parcel.integration_verbose_window WHERE endpoint_code = 'notary' AND disabled_at IS NULL`); c != 1 {
		t.Fatal("cửa sổ còn hạn không được đóng")
	}
	if c := count(t, `SELECT count(*) FROM land_parcel.integration_outbox_event a JOIN land_parcel.integration_outbox_event s
		ON s.aggregate_id = a.aggregate_id AND s.event_name = 'security.alert_raised'
		WHERE a.event_name = 'audit.entry_recorded' AND a.payload->>'category' = 'config_change'
		AND a.payload->>'action_code' = 'integration.verbose_logging.disable' AND a.payload->>'target_id' = $1
		AND a.actor_kind = 'system' AND s.payload->>'alert_code' = 'integration_verbose_logging_disabled'
		AND NOT (a.payload::text LIKE '%Gỡ lỗi tờ khai%') AND NOT (s.payload::text LIKE '%Gỡ lỗi tờ khai%')`, opened.ID); c != 1 {
		t.Fatalf("kiểm toán config_change và cảnh báo tắt ghi tạm (không mang lý do): %d", c)
	}
	if n, err := st.ExpireVerboseWindows(ctx, now); err != nil || n != 0 {
		t.Fatalf("lần quét sau không đóng lại: %v %d", err, n)
	}
}
