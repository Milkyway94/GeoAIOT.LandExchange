package adminapi

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/jackc/pgx/v5/pgconn"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/anchor"
)

type fakeAnchors struct {
	refs  map[string]*anchor.Ref
	err   error
	calls [][]string
}

func (f *fakeAnchors) SyncErrorResolutions(_ context.Context, ids []string) (map[string]*anchor.Ref, error) {
	f.calls = append(f.calls, ids)
	return f.refs, f.err
}

func anchorOf(t *testing.T, body map[string]any) any {
	t.Helper()
	d, ok := body["data"].(map[string]any)
	if !ok {
		t.Fatalf("thiếu data: %v", body)
	}
	v, ok := d["anchor"]
	if !ok {
		t.Fatalf("SyncError phải có trường anchor: %v", d)
	}
	return v
}

// SyncError.anchor: null khi chưa có quyết định (không gọi blockchain-service); quyết định đã có mà
// blockchain-service chưa nhận khoá thì pending; có lô primary thì đúng giá trị phản hồi; không đọc
// được thì null. Không bao giờ có giá trị giả.
func TestSyncErrorAnchor(t *testing.T) {
	h, _, mux := newTest(access.PermSyncResolve)
	fa := &fakeAnchors{refs: map[string]*anchor.Ref{}}
	h.Anchors = fa
	path := "/api/v1/admin/sync-errors/" + errID

	_, body := do(t, mux, "GET", path, "ok", "", nil)
	if anchorOf(t, body) != nil || len(fa.calls) != 0 {
		t.Fatalf("chưa quyết định: anchor phải null, không gọi blockchain: %v %v", body, fa.calls)
	}

	rec, body := do(t, mux, "POST", path+"/resolve", "ok",
		`{"resolution_action":"confirm_platform","resolution_note":"Giữ dữ liệu sàn, đề nghị chỉnh lý ở nguồn."}`, nil)
	a, _ := anchorOf(t, body).(map[string]any)
	if rec.Code != 200 || a["status"] != "pending" || a["tx_hash"] != nil || a["id"] != nil {
		t.Fatalf("vừa quyết định: anchor pending, không mã: %d %v", rec.Code, body)
	}
	for _, k := range []string{"network", "anchor_role", "cross_check_status", "anchor_mode"} {
		if _, has := a[k]; has {
			t.Fatalf("dạng chờ QT-AP6 không có %s: %v", k, a)
		}
	}
	key, _ := body["data"].(map[string]any)["resolution_audit_log_id"].(string)
	if key == "" || key == errID {
		t.Fatalf("thiếu resolution_audit_log_id: %v", body)
	}

	_, body = do(t, mux, "GET", path, "ok", "", nil)
	a, _ = anchorOf(t, body).(map[string]any)
	if a["status"] != "pending" || len(fa.calls) != 1 || fa.calls[0][0] != key {
		t.Fatalf("khoá chưa có ở blockchain-service: pending: %v %v", a, fa.calls)
	}

	tx, chain, block := "0xabc", "20261", int64(42)
	at := time.Date(2026, 12, 13, 2, 0, 0, 0, time.UTC)
	fa.refs = map[string]*anchor.Ref{key: {Status: "confirmed", Detail: &anchor.Detail{ID: "a1", GroupID: "g1",
		Mode: "batch", Network: "besu", Role: "primary", Status: "confirmed", CrossCheck: "not_applicable",
		MerkleRoot: []byte{0xab, 0xcd}, EventCount: 3, ChainID: &chain, TxHash: &tx, BlockNumber: &block, ConfirmedAt: &at}}}
	_, body = do(t, mux, "GET", path, "ok", "", nil)
	a, _ = anchorOf(t, body).(map[string]any)
	if a["status"] != "confirmed" || a["tx_hash"] != tx || a["network"] != "besu" || a["merkle_root"] != "abcd" ||
		a["block_number"].(float64) != 42 || a["confirmed_at"] != "2026-12-13T09:00:00+07:00" {
		t.Fatalf("lô primary: %v", a)
	}

	_, body = do(t, mux, "GET", "/api/v1/admin/sync-errors", "ok", "", nil)
	item := body["data"].([]any)[0].(map[string]any)
	if item["anchor"].(map[string]any)["status"] != "confirmed" {
		t.Fatalf("danh sách cũng có anchor: %v", item)
	}

	fa.err = errors.New("unavailable")
	_, body = do(t, mux, "GET", path, "ok", "", nil)
	if anchorOf(t, body) != nil {
		t.Fatalf("không đọc được: anchor null: %v", body)
	}
	h.Anchors = nil
	_, body = do(t, mux, "GET", path, "ok", "", nil)
	if anchorOf(t, body) != nil {
		t.Fatal("không có bộ đọc: anchor null")
	}

}

// QT-I7: hành động không hợp lệ với mã lỗi trả 400 VALIDATION_FAILED, bản ghi không đổi.
func TestResolveActionByErrorCode(t *testing.T) {
	path := "/api/v1/admin/sync-errors/" + errID + "/resolve"
	for _, tc := range []struct {
		code, action string
		status       int
	}{
		{"e_mismatch_owner", "no_action", 400},
		{"e_mismatch_owner", "manual_assign", 400},
		{"e_mismatch_owner", "select_admin_unit", 400},
		{"e_area_diff", "no_action", 400},
		{"e_addr_unresolved", "confirm_external", 400},
		{"e_addr_unresolved", "no_action", 400},
		{"e_treasury_ref", "manual_assign", 400},
		{"e_treasury_ref", "confirm_external", 400},
		{"e_cert_not_found", "manual_assign", 400},
		{"e_cert_not_found", "no_action", 200},
		{"e_other", "no_action", 200},
		{"e_area_diff", "confirm_external", 200},
	} {
		t.Run(tc.code+"/"+tc.action, func(t *testing.T) {
			_, fs, mux := newTest(access.PermSyncResolve)
			fs.row.ErrorCode = tc.code
			rec, body := do(t, mux, "POST", path, "ok",
				fmt.Sprintf(`{"resolution_action":%q,"resolution_note":"Ghi chú xử lý đủ mười ký tự."}`, tc.action), nil)
			if rec.Code != tc.status {
				t.Fatalf("%d %s", rec.Code, rec.Body.String())
			}
			if tc.status == 400 {
				if errCode(body) != "VALIDATION_FAILED" || fs.row.Status != "open" || len(fs.outbox) != 0 {
					t.Fatalf("không được ghi: %s %+v", rec.Body.String(), fs.row)
				}
				return
			}
			want := "resolved"
			if tc.action == "no_action" {
				want = "ignored" // QT-I8
			}
			d := body["data"].(map[string]any)
			if d["status"] != want || d["resolved_at"] == nil || len(fs.outbox) != 2 {
				t.Fatalf("muốn %s kèm nhật ký: %v %d", want, d, len(fs.outbox))
			}
		})
	}
}

// id sai dạng ở mọi đường /admin/sync-errors/{id}: 400 ValidationError, không chạm kho.
func TestMalformedIDValidation(t *testing.T) {
	_, fs, mux := newTest(access.PermSyncResolve)
	for _, tc := range []struct{ method, path, body string }{
		{"GET", "/api/v1/admin/sync-errors/abc", ""},
		{"GET", "/api/v1/admin/sync-errors/0193b8a4-7c1e-7d2a-9f3b-00000000e1zz", ""},
		{"POST", "/api/v1/admin/sync-errors/abc/resolve", `{"resolution_action":"confirm_platform","resolution_note":"Ghi chú đủ mười ký tự."}`},
	} {
		rec, body := do(t, mux, tc.method, tc.path, "ok", tc.body, nil)
		e, _ := body["error"].(map[string]any)
		det, _ := e["details"].([]any)
		if rec.Code != 400 || errCode(body) != "VALIDATION_FAILED" || len(det) == 0 ||
			det[0].(map[string]any)["field"] != "id" {
			t.Fatalf("%s %s: %d %s", tc.method, tc.path, rec.Code, rec.Body.String())
		}
	}
	if fs.row.Status != "open" {
		t.Fatal("không được ghi")
	}
}

// GET /admin/sync-jobs dùng integration.log.read (T2.C3); parcel.sync.trigger không đủ để đọc, và
// integration.log.read không đủ để chạy phiên.
func TestSyncJobsPermissions(t *testing.T) {
	_, _, mux := newTest(access.PermSyncTrigger)
	if rec, body := do(t, mux, "GET", "/api/v1/admin/sync-jobs", "ok", "", nil); rec.Code != 403 || errCode(body) != "PERMISSION_DENIED" {
		t.Fatalf("parcel.sync.trigger không đọc được lịch sử: %d", rec.Code)
	}
	_, fs, mux := newTest(access.PermIntegrationLogRead)
	if rec, _ := do(t, mux, "GET", "/api/v1/admin/sync-jobs", "ok", "", nil); rec.Code != 200 {
		t.Fatalf("integration.log.read: %d %s", rec.Code, rec.Body.String())
	}
	rec, body := do(t, mux, "POST", "/api/v1/admin/sync-jobs", "ok", `{"endpoint_code":"ilis","job_type":"ilis_delta"}`,
		map[string]string{"Idempotency-Key": "0193b8a4-7c1e-7d2a-9f3b-00000000k002"})
	if rec.Code != 403 || errCode(body) != "PERMISSION_DENIED" || fs.jobs != 0 {
		t.Fatalf("integration.log.read không chạy được phiên: %d", rec.Code)
	}
}

// fail ánh xạ lỗi PostgreSQL qua libs/go/apperr/pgerr (docs/04 mục 1.5), không lộ tên ràng buộc
// ngoài phạm vi bảng ánh xạ; lỗi không nhận ra vẫn 500.
func TestFailUsesPgerr(t *testing.T) {
	h, _, _ := newTest()
	for _, tc := range []struct {
		err    error
		status int
		code   string
	}{
		{fmt.Errorf("ghi: %w", &pgconn.PgError{Code: "23514", ConstraintName: "chk_seq_resolution"}), 400, string(apperr.ValidationFailed)},
		{fmt.Errorf("ghi: %w", &pgconn.PgError{Code: "40001"}), 409, string(apperr.ConflictStaleVersion)},
		{fmt.Errorf("ghi: %w", &pgconn.PgError{Code: "23505", ConstraintName: "uq_sync_error_target"}), 409, string(apperr.ConflictDuplicate)},
		{fmt.Errorf("ghi: %w", &pgconn.PgError{Code: "P0001", Message: "thông điệp lạ"}), 500, string(apperr.InternalError)},
		{errors.New("lỗi khác"), 500, string(apperr.InternalError)},
	} {
		rec := httptest.NewRecorder()
		h.fail(context.Background(), rec, "req-1", "thử", tc.err)
		var body map[string]any
		_ = json.Unmarshal(rec.Body.Bytes(), &body)
		if rec.Code != tc.status || errCode(body) != tc.code {
			t.Errorf("%v: %d %s", tc.err, rec.Code, rec.Body.String())
		}
	}
}

// Dòng đóng trước T2.C6 (chk_seq_resolution_audit NOT VALID) không có resolution_audit_log_id: khoá
// ghi mốc của nó khi đó là id bản ghi lỗi (docs/09 mục 9.6), nên tra theo id đó; DTO trả null.
func TestSyncErrorAnchorLegacyKey(t *testing.T) {
	h, fs, mux := newTest(access.PermSyncResolve)
	fa := &fakeAnchors{refs: map[string]*anchor.Ref{}}
	h.Anchors = fa
	action, note := "confirm_platform", "Quyết định trước T2.C6 (giả lập)."
	fs.row.Status, fs.row.ResolutionAction, fs.row.ResolutionNote = "resolved", &action, &note
	_, body := do(t, mux, "GET", "/api/v1/admin/sync-errors/"+errID, "ok", "", nil)
	a, _ := anchorOf(t, body).(map[string]any)
	if a["status"] != "pending" || len(fa.calls) != 1 || fa.calls[0][0] != errID ||
		body["data"].(map[string]any)["resolution_audit_log_id"] != nil {
		t.Fatalf("%v %v", body, fa.calls)
	}
}
