package events

import (
	"context"
	"errors"
	"slices"
	"testing"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
)

const (
	privacyReqID = "0193B8A4-7C1E-7D2A-9F3B-0000000000D1"
	leader1      = "0193b8a4-7c1e-7d2a-9f3b-0000000000f1"
	leader2      = "0193b8a4-7c1e-7d2a-9f3b-0000000000f2"
)

type fakeOfficers struct {
	ids        []string
	cityIDs    []string
	err        error
	role, unit string
	cityCalls  int
}

func (f *fakeOfficers) OfficersInUnit(_ context.Context, role, unit string) ([]string, error) {
	f.role, f.unit = role, unit
	return f.ids, f.err
}

func (f *fakeOfficers) CityWideOfficers(_ context.Context, role string) ([]string, error) {
	f.role = role
	f.cityCalls++
	return f.cityIDs, f.err
}

func privacyPayload() map[string]any {
	return map[string]any{"request_id": privacyReqID, "request_code": "YC-CTDL-2026-00418",
		"due_at": "2026-12-17T02:30:00Z", "admin_unit_code": "31117"}
}

func TestTopicsIncludePrivacyRequest(t *testing.T) {
	want := kafka.TopicForEvent("privacy_request.overdue")
	for _, tp := range Topics {
		if tp == want {
			return
		}
	}
	t.Fatalf("thiếu topic %s trong %v", want, Topics)
}

func TestPrivacyDeadlineNotifiesUnitLeadersInApp(t *testing.T) {
	for name, tpl := range map[string]string{"privacy_request.due_soon": PrivacyDueSoonTemplate,
		"privacy_request.overdue": PrivacyOverdueTemplate} {
		t.Run(name, func(t *testing.T) {
			h, p := handler(fakeCases{})
			off := &fakeOfficers{ids: []string{leader1, leader2}}
			h.Officers = off
			e := env(name, privacyPayload())
			for i := 0; i < 2; i++ {
				if err := h.Handle(context.Background(), e); err != nil {
					t.Fatal(err)
				}
			}
			if off.role != "unit_leader" || off.unit != "31117" {
				t.Fatalf("tra lãnh đạo đơn vị theo phường, xã của yêu cầu: %q %q", off.role, off.unit)
			}
			if len(p.tasks) != 4 || p.tasks[0].MessageID != p.tasks[2].MessageID || p.tasks[0].MessageID == p.tasks[1].MessageID {
				t.Fatalf("mỗi lãnh đạo một tác vụ, message_id ổn định khi phát lại: %v", p.keys)
			}
			tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
			if err != nil {
				t.Fatal(err)
			}
			if tk.Recipient != (dispatch.Recipient{Kind: "officer", ID: leader1}) || tk.TemplateCode != tpl || tk.Channel != "in_app" ||
				tk.DedupKey != tpl+":0193b8a4-7c1e-7d2a-9f3b-0000000000d1:"+leader1 {
				t.Fatalf("tác vụ: %+v", tk)
			}
			// 02:30Z là 09:30 giờ Việt Nam; chỉ mã yêu cầu và hạn, không dữ liệu cá nhân.
			if tk.Variables["request_code"] != "YC-CTDL-2026-00418" || tk.Variables["due_at"] != "09:30 17/12/2026" ||
				len(tk.Variables) != 2 || tk.DeepLink == nil || *tk.DeepLink != "/admin/yeu-cau-du-lieu" {
				t.Fatalf("biến mẫu: %v", tk.Variables)
			}
		})
	}
}

func TestPrivacyDeadlineErrors(t *testing.T) {
	bad := map[string]func(map[string]any){
		"request_id sai":         func(m map[string]any) { m["request_id"] = "x" },
		"thiếu request_code":     func(m map[string]any) { m["request_code"] = " " },
		"thiếu due_at":           func(m map[string]any) { delete(m, "due_at") },
		"admin_unit_code rỗng":   func(m map[string]any) { m["admin_unit_code"] = " " },
		"assigned_officer sai":   func(m map[string]any) { m["assigned_officer_id"] = "khong-phai-uuid" },
		"phiên bản sự kiện khác": nil,
	}
	for name, mut := range bad {
		h, p := handler(fakeCases{})
		h.Officers = &fakeOfficers{ids: []string{leader1}}
		pl := privacyPayload()
		e := env("privacy_request.due_soon", pl)
		if mut != nil {
			mut(pl)
			e = env("privacy_request.due_soon", pl)
		} else {
			e.EventVersion = 2
		}
		if err := h.Handle(context.Background(), e); !retry.IsPermanent(err) {
			t.Fatalf("%s: phải là lỗi vĩnh viễn (dead letter), được %v", name, err)
		}
		if len(p.tasks) != 0 {
			t.Fatalf("%s: không được xếp tác vụ", name)
		}
	}
	// Không có lãnh đạo nào: dead letter, không bỏ âm thầm.
	h, _ := handler(fakeCases{})
	h.Officers = &fakeOfficers{}
	if err := h.Handle(context.Background(), env("privacy_request.overdue", privacyPayload())); !errors.Is(err, ErrNoRecipients) ||
		!retry.IsPermanent(err) {
		t.Fatalf("không có người nhận: %v", err)
	}
	// identity-service lỗi: thử lại.
	h.Officers = &fakeOfficers{err: errors.New("gọi AccessService.ListOfficersForAssignment: Unavailable")}
	if err := h.Handle(context.Background(), env("privacy_request.overdue", privacyPayload())); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi tạm thời phải thử lại: %v", err)
	}
}

const assignedOfficer = "0193B8A4-7C1E-7D2A-9F3B-0000000000A1"

// Cán bộ được giao (assigned_officer_id, T4.C2) nhận cùng lãnh đạo đơn vị, mỗi người một lần.
func TestPrivacyDeadlineNotifiesAssignedOfficer(t *testing.T) {
	h, p := handler(fakeCases{})
	h.Officers = &fakeOfficers{ids: []string{leader1, "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"}}
	pl := privacyPayload()
	pl["assigned_officer_id"] = assignedOfficer
	if err := h.Handle(context.Background(), env("privacy_request.due_soon", pl)); err != nil {
		t.Fatal(err)
	}
	if len(p.tasks) != 2 {
		t.Fatalf("cán bộ được giao và một lãnh đạo, không trùng: %d tác vụ", len(p.tasks))
	}
	tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if err != nil {
		t.Fatal(err)
	}
	if tk.Recipient.ID != "0193b8a4-7c1e-7d2a-9f3b-0000000000a1" || tk.Recipient.Kind != "officer" {
		t.Fatalf("người nhận đầu là cán bộ được giao: %+v", tk.Recipient)
	}
	// Không có lãnh đạo nào nhưng có cán bộ được giao: vẫn gửi cán bộ được giao.
	h, p = handler(fakeCases{})
	h.Officers = &fakeOfficers{}
	if err := h.Handle(context.Background(), env("privacy_request.overdue", pl)); err != nil || len(p.tasks) != 1 {
		t.Fatalf("chỉ cán bộ được giao: %v, %d tác vụ", err, len(p.tasks))
	}
}

// admin_unit_code vắng hoặc null: lãnh đạo có phạm vi toàn thành phố (ListCityWideOfficersByRole), không dead letter.
func TestPrivacyDeadlineCityWide(t *testing.T) {
	for name, mut := range map[string]func(map[string]any){
		"null": func(m map[string]any) { m["admin_unit_code"] = nil },
		"vắng": func(m map[string]any) { delete(m, "admin_unit_code") },
	} {
		h, p := handler(fakeCases{})
		off := &fakeOfficers{ids: []string{leader1}, cityIDs: []string{leader2}}
		h.Officers = off
		pl := privacyPayload()
		mut(pl)
		if err := h.Handle(context.Background(), env("privacy_request.overdue", pl)); err != nil {
			t.Fatalf("%s: %v", name, err)
		}
		if off.cityCalls != 1 || off.unit != "" || off.role != "unit_leader" || len(p.tasks) != 1 {
			t.Fatalf("%s: tra toàn thành phố một lần, không tra theo đơn vị: %+v, %d tác vụ", name, off, len(p.tasks))
		}
		tk, _ := dispatch.ParseTask(p.tasks[0].Body, "in_app")
		if tk.Recipient.ID != leader2 {
			t.Fatalf("%s: người nhận toàn thành phố: %+v", name, tk.Recipient)
		}
	}
	// Không có ai toàn thành phố: dead letter (ghi nhật ký, không bỏ âm thầm).
	h, _ := handler(fakeCases{})
	h.Officers = &fakeOfficers{}
	pl := privacyPayload()
	pl["admin_unit_code"] = nil
	if err := h.Handle(context.Background(), env("privacy_request.due_soon", pl)); !errors.Is(err, ErrNoRecipients) || !retry.IsPermanent(err) {
		t.Fatalf("không có người nhận toàn thành phố: %v", err)
	}
}

func periodicPayload() map[string]any {
	return map[string]any{"periodic_report_id": "0193B8A4-7C1E-7D2A-9F3B-0000000000E1", "schedule_code": "BC-QUY-GIA-LAP",
		"period_label": "Quý IV/2026", "due_at": "2027-01-15T10:00:00Z", "admin_unit_code": "31117"}
}

func TestTopicsIncludePeriodicReport(t *testing.T) {
	if !slices.Contains(Topics, "gddd.domain.periodic_report") {
		t.Fatalf("thiếu topic gddd.domain.periodic_report trong %v", Topics)
	}
}

// periodic_report.overdue (QT-PP7): lãnh đạo đơn vị theo admin_unit_code, kỳ cấp thành phố thì toàn thành phố.
func TestPeriodicReportOverdue(t *testing.T) {
	h, p := handler(fakeCases{})
	off := &fakeOfficers{ids: []string{leader1, leader2}}
	h.Officers = off
	e := env("periodic_report.overdue", periodicPayload())
	for i := 0; i < 2; i++ {
		if err := h.Handle(context.Background(), e); err != nil {
			t.Fatal(err)
		}
	}
	if off.role != "unit_leader" || off.unit != "31117" || len(p.tasks) != 4 || p.tasks[0].MessageID != p.tasks[2].MessageID {
		t.Fatalf("mỗi lãnh đạo một tác vụ, ổn định khi phát lại: %+v %d", off, len(p.tasks))
	}
	tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if err != nil {
		t.Fatal(err)
	}
	if tk.TemplateCode != PeriodicReportOverdueTemplate || tk.Recipient != (dispatch.Recipient{Kind: "officer", ID: leader1}) ||
		tk.DedupKey != PeriodicReportOverdueTemplate+":0193b8a4-7c1e-7d2a-9f3b-0000000000e1:"+leader1 ||
		tk.Variables["period_label"] != "Quý IV/2026" || tk.Variables["schedule_code"] != "BC-QUY-GIA-LAP" ||
		tk.Variables["due_at"] != "17:00 15/01/2027" || len(tk.Variables) != 3 || tk.DeepLink == nil || *tk.DeepLink != "/admin/bao-cao-dinh-ky" {
		t.Fatalf("tác vụ: %+v", tk)
	}

	h, p = handler(fakeCases{})
	off = &fakeOfficers{cityIDs: []string{leader2}}
	h.Officers = off
	pl := periodicPayload()
	delete(pl, "admin_unit_code")
	if err := h.Handle(context.Background(), env("periodic_report.overdue", pl)); err != nil || off.cityCalls != 1 || len(p.tasks) != 1 {
		t.Fatalf("kỳ cấp thành phố: %v %+v %d", err, off, len(p.tasks))
	}

	for name, mut := range map[string]func(map[string]any){
		"id sai":        func(m map[string]any) { m["periodic_report_id"] = "x" },
		"thiếu lịch":    func(m map[string]any) { m["schedule_code"] = "" },
		"thiếu nhãn kỳ": func(m map[string]any) { delete(m, "period_label") },
		"thiếu hạn":     func(m map[string]any) { delete(m, "due_at") },
		"đơn vị rỗng":   func(m map[string]any) { m["admin_unit_code"] = "" },
	} {
		h, p := handler(fakeCases{})
		h.Officers = &fakeOfficers{ids: []string{leader1}}
		pl := periodicPayload()
		mut(pl)
		if err := h.Handle(context.Background(), env("periodic_report.overdue", pl)); !retry.IsPermanent(err) || len(p.tasks) != 0 {
			t.Fatalf("%s: lỗi vĩnh viễn, không xếp tác vụ: %v", name, err)
		}
	}
	h, _ = handler(fakeCases{})
	h.Officers = &fakeOfficers{}
	if err := h.Handle(context.Background(), env("periodic_report.overdue", periodicPayload())); !errors.Is(err, ErrNoRecipients) {
		t.Fatalf("không có lãnh đạo: dead letter, được %v", err)
	}
}
