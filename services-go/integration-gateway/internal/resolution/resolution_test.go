package resolution

import (
	"errors"
	"strings"
	"testing"
	"time"
)

const note = "Đã đối chiếu hồ sơ gốc, căn cứ biên bản."

func TestDecide(t *testing.T) {
	owner := Current{ID: "x", ErrorCode: "e_mismatch_owner", Status: "open", ParcelID: "p"}
	addr := Current{ID: "y", ErrorCode: CodeAddrUnresolved, Status: "investigating", Candidates: []string{"92TA", "92AB"}}
	tests := []struct {
		name       string
		cur        Current
		req        Request
		wantStatus string
		wantField  string
		wantClosed bool
	}{
		{"xác nhận theo iLIS, mở khoá", owner, Request{Action: ActionConfirmExternal, Note: note, UnlockParcel: true}, "resolved", "", false},
		{"giữ dữ liệu sàn", owner, Request{Action: ActionConfirmPlatform, Note: note}, "resolved", "", false},
		{"không xử lý", owner, Request{Action: ActionNoAction, Note: note}, "ignored", "", false},
		{"chuyển người khác", owner, Request{Action: ActionManualAssign, Note: note}, "investigating", "", false},
		{"chọn đơn vị trong ứng viên", addr, Request{Action: ActionSelectAdminUnit, AdminUnitCode: "92AB", Note: note}, "resolved", "", false},
		{"ghi chú ngắn", owner, Request{Action: ActionNoAction, Note: " ngắn  "}, "", "resolution_note", false},
		{"hành động lạ", owner, Request{Action: "overwrite_ilis", Note: note}, "", "resolution_action", false},
		{"chọn đơn vị cho lỗi chủ sử dụng", owner, Request{Action: ActionSelectAdminUnit, AdminUnitCode: "92TA", Note: note}, "", "resolution_action", false},
		{"confirm_external cho địa chỉ", addr, Request{Action: ActionConfirmExternal, Note: note}, "", "resolution_action", false},
		{"thiếu đơn vị", addr, Request{Action: ActionSelectAdminUnit, Note: note}, "", "admin_unit_code", false},
		{"đơn vị ngoài ứng viên", addr, Request{Action: ActionSelectAdminUnit, AdminUnitCode: "92XX", Note: note}, "", "admin_unit_code", false},
		{"đơn vị thừa", owner, Request{Action: ActionNoAction, AdminUnitCode: "92TA", Note: note}, "", "admin_unit_code", false},
		{"mở khoá khi không xử lý", owner, Request{Action: ActionNoAction, Note: note, UnlockParcel: true}, "", "unlock_parcel", false},
		{"mở khoá khi không có thửa", Current{ErrorCode: "e_area_diff", Status: "open"}, Request{Action: ActionConfirmPlatform, Note: note, UnlockParcel: true}, "", "unlock_parcel", false},
		{"đã xử lý", Current{ErrorCode: "e_area_diff", Status: "resolved"}, Request{Action: ActionNoAction, Note: note}, "", "", true},
		{"đã bỏ qua", Current{ErrorCode: "e_area_diff", Status: "ignored"}, Request{Action: ActionNoAction, Note: note}, "", "", true},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			d, err := Decide(tc.cur, tc.req)
			var fe *FieldError
			switch {
			case tc.wantClosed:
				if !errors.Is(err, ErrClosed) {
					t.Fatalf("muốn ErrClosed, được %v", err)
				}
			case tc.wantField != "":
				if !errors.As(err, &fe) || fe.Field != tc.wantField {
					t.Fatalf("muốn lỗi trường %s, được %v", tc.wantField, err)
				}
			default:
				if err != nil || d.Status != tc.wantStatus || d.Note != strings.TrimSpace(tc.req.Note) {
					t.Fatalf("được %+v %v", d, err)
				}
				if d.Final != (d.Status != "investigating") {
					t.Fatalf("Final sai: %+v", d)
				}
			}
		})
	}
}

func TestCanonicalStable(t *testing.T) {
	at := time.Date(2026, 12, 13, 9, 30, 0, 123, time.FixedZone("ICT", 7*3600))
	r := Record{SyncErrorID: "a", EndpointCode: "ilis", ErrorCode: "e_area_diff", Action: ActionConfirmPlatform,
		Status: "resolved", Note: "<căn cứ> & ghi chú", DecidedBy: "o", DecidedAt: at, Version: 3}
	b, err := Canonical(r)
	if err != nil {
		t.Fatal(err)
	}
	want := `{"admin_unit_code":null,"canonicalization_version":1,"endpoint_code":"ilis","error_code":"e_area_diff",` +
		`"parcel_id":null,"resolution_action":"confirm_platform","resolution_note":"<căn cứ> & ghi chú",` +
		`"resolved_at":"2026-12-13T02:30:00.000000123Z","resolved_by":"o","status":"resolved","sync_error_id":"a",` +
		`"unlock_parcel":false,"version":3}`
	if string(b) != want {
		t.Fatalf("tuần tự hoá chuẩn đổi:\n%s\n%s", b, want)
	}
	h, err := Hash(r)
	if err != nil || len(h) != 64 {
		t.Fatalf("%q %v", h, err)
	}
}
