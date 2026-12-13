//go:build integration

package itest

import (
	"context"
	"crypto/sha256"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// rowVersion đọc version và updated_at (dạng số micro giây kể từ epoch) của một dòng.
func rowVersion(t *testing.T, id string) (int, int) {
	t.Helper()
	v := queryInt(t, `SELECT version FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, id)
	u := queryInt(t, `SELECT (extract(epoch FROM updated_at) * 1000000)::bigint FROM land_parcel.sync_error_queue
		WHERE id = $1::uuid`, id)
	return v, u
}

// T2.10f, docs/03 mục 10.5 bước 2, docs/04 QT-I10 (T2.C8): lệch tái phát chỉ tăng occurrence_count
// trên dòng đóng cũng tăng version và cập nhật updated_at; phán quyết giữ nguyên.
func TestSyncErrorRecurrenceBumpsVersion(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	const target = "ILIS-GL-RECUR-F1"
	first, err := e.store.QueueError(ctx, ownerInput(target, "Người giả lập B"))
	if err != nil || !first.New {
		t.Fatalf("%+v %v", first, err)
	}
	closeSyncError(t, first.ID, "resolved", "confirm_platform")
	v0, u0 := rowVersion(t, first.ID)
	for i := 1; i <= 2; i++ {
		kept, err := e.store.QueueError(ctx, ownerInput(target, "Người giả lập B"))
		if err != nil || !kept.Skipped || kept.ID != first.ID {
			t.Fatalf("lần %d: %+v %v", i, kept, err)
		}
		v, u := rowVersion(t, first.ID)
		if v != v0+i || u <= u0 {
			t.Fatalf("lần %d: version %d → %d, updated_at %d → %d", i, v0, v, u0, u)
		}
		u0 = u
	}
	if got := queryStrings(t, `SELECT status::text || '|' || resolution_action || '|' || occurrence_count::text
		FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, first.ID); joined(got) != "resolved|confirm_platform|3" {
		t.Fatalf("phán quyết bị sửa: %v", got)
	}
}

// T2.10f, docs/03 mục 10.5 bước 2 (T2.C8): tra quyết định đóng gần nhất bỏ qua dòng có
// reconcile_request_id, kể cả khi dòng đó cùng khoá (e_cert_not_found, parcel_id và ilis_parcel_id
// rỗng) và đóng muộn hơn; dòng của công dân không bị đụng.
func TestRecurrenceIgnoresClosedReconcileRow(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	in := store.ErrorInput{Endpoint: "ilis", Code: "e_cert_not_found", Message: "giả lập",
		PlatformValue: map[string]any{"certificate_no": "GL 000909"}, ExternalValue: map[string]any{"found": false},
		At: time.Now()}
	syncRow, err := e.store.QueueError(ctx, in)
	if err != nil || !syncRow.New {
		t.Fatalf("%+v %v", syncRow, err)
	}
	closeSyncError(t, syncRow.ID, "resolved", "confirm_platform")

	sum := sha256.Sum256([]byte(`{"f":1}`))
	rec, err := e.store.QueueReconcileRequest(ctx, store.ReconcileInput{Endpoint: "ilis", RequestID: reqA,
		CitizenID: citizenA, PayloadSHA256: sum[:], CertificateNo: "GL 000909", At: time.Now()})
	if err != nil || !rec.Created {
		t.Fatalf("%+v %v", rec, err)
	}
	closeSyncError(t, rec.SyncErrorID, "resolved", "confirm_platform") // đóng muộn hơn dòng đồng bộ
	rv, ru := rowVersion(t, rec.SyncErrorID)
	recOcc := queryInt(t, `SELECT occurrence_count FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, rec.SyncErrorID)

	in.At = time.Now()
	kept, err := e.store.QueueError(ctx, in)
	if err != nil || !kept.Skipped || kept.ID != syncRow.ID || kept.Occurrences != 2 {
		t.Fatalf("phải giữ quyết định của dòng đồng bộ, không xét dòng công dân: %+v %v", kept, err)
	}
	if v, u := rowVersion(t, rec.SyncErrorID); v != rv || u != ru ||
		queryInt(t, `SELECT occurrence_count FROM land_parcel.sync_error_queue WHERE id = $1::uuid`, rec.SyncErrorID) != recOcc {
		t.Fatal("dòng yêu cầu đối chiếu của công dân không được sửa")
	}
}

// T2.10f, docs/04 QT-I11 (T2.C8): GET /admin/sync-errors và chi tiết trả reconcile_request_id; null
// với bản ghi do đồng bộ phát hiện; không trả danh tính công dân.
func TestAdminSyncErrorReconcileRequestID(t *testing.T) {
	a := newAdminEnv(t)
	ids := seedErrors(t)
	ctx := context.Background()
	st, err := store.Open(ctx, svcURL)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(st.Close)
	sum := sha256.Sum256([]byte(`{"g":1}`))
	rec, err := st.QueueReconcileRequest(ctx, store.ReconcileInput{Endpoint: "ilis", RequestID: reqB,
		CitizenID: citizenB, PayloadSHA256: sum[:], CertificateNo: "GL 000102", AdminUnitCode: wardA, At: time.Now()})
	if err != nil || !rec.Created {
		t.Fatalf("%+v %v", rec, err)
	}
	tok := a.token(t, officerA, time.Minute, a.key)
	want := map[string]any{ids["A"]: nil, ids["C"]: nil, rec.SyncErrorID: reqB}

	code, body, _ := a.call(t, "GET", "/api/v1/admin/sync-errors", tok, "", nil)
	if code != 200 {
		t.Fatalf("%d %v", code, body)
	}
	items := body["data"].([]any)
	if len(items) != len(want) {
		t.Fatalf("danh sách: %v", body)
	}
	for _, x := range items {
		checkReconcileField(t, x.(map[string]any), want)
	}
	for id := range want {
		code, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors/"+id, tok, "", nil)
		if code != 200 {
			t.Fatalf("%d %v", code, body)
		}
		checkReconcileField(t, body["data"].(map[string]any), want)
	}
}

func checkReconcileField(t *testing.T, it map[string]any, want map[string]any) {
	t.Helper()
	exp, ok := want[it["id"].(string)]
	if !ok {
		t.Fatalf("bản ghi lạ: %v", it)
	}
	if v, has := it["reconcile_request_id"]; !has || v != exp {
		t.Fatalf("reconcile_request_id = %v, cần %v: %v", v, exp, it)
	}
	for _, k := range []string{"requested_by_citizen_id", "request_payload_sha256", "citizen_id"} {
		if _, has := it[k]; has {
			t.Fatalf("không được trả %s: %v", k, it)
		}
	}
}
