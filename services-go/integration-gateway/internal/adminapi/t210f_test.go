package adminapi

import (
	"testing"

	"gddd-cantho/services-go/integration-gateway/internal/access"
)

// T2.10f, docs/04 QT-I11 (T2.C8): SyncError trả reconcile_request_id (uuid hoặc null) ở danh sách và
// chi tiết; không trả danh tính công dân (requested_by_citizen_id, request_payload_sha256).
func TestSyncErrorReconcileRequestID(t *testing.T) {
	_, fs, mux := newTest(access.PermSyncResolve)
	items := func() []map[string]any {
		t.Helper()
		rec, list := do(t, mux, "GET", "/api/v1/admin/sync-errors", "ok", "", nil)
		if rec.Code != 200 {
			t.Fatalf("%d %s", rec.Code, rec.Body.String())
		}
		rec, one := do(t, mux, "GET", "/api/v1/admin/sync-errors/"+errID, "ok", "", nil)
		if rec.Code != 200 {
			t.Fatalf("%d %s", rec.Code, rec.Body.String())
		}
		return []map[string]any{list["data"].([]any)[0].(map[string]any), one["data"].(map[string]any)}
	}
	for _, it := range items() {
		if v, ok := it["reconcile_request_id"]; !ok || v != nil {
			t.Fatalf("bản ghi do đồng bộ phát hiện: reconcile_request_id phải có mặt và null: %v", it)
		}
	}
	reqID := "0193b8a4-7c1e-7d2a-9f3b-00000000f00d"
	row := fs.row
	row.ReconcileRequestID = &reqID
	fs.row = row
	for _, it := range items() {
		if it["reconcile_request_id"] != reqID {
			t.Fatalf("yêu cầu đối chiếu của công dân: %v", it)
		}
		for _, k := range []string{"requested_by_citizen_id", "request_payload_sha256", "citizen_id"} {
			if _, ok := it[k]; ok {
				t.Fatalf("không được trả %s: %v", k, it)
			}
		}
	}
}
