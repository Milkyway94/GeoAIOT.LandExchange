package events

import (
	"context"
	"errors"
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
	err        error
	role, unit string
}

func (f *fakeOfficers) OfficersInUnit(_ context.Context, role, unit string) ([]string, error) {
	f.role, f.unit = role, unit
	return f.ids, f.err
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
		"admin_unit_code null":   func(m map[string]any) { m["admin_unit_code"] = nil },
		"admin_unit_code vắng":   func(m map[string]any) { delete(m, "admin_unit_code") },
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
	if err := h.Handle(context.Background(), env("privacy_request.overdue", privacyPayload())); !errors.Is(err, ErrNoPrivacyRecipients) ||
		!retry.IsPermanent(err) {
		t.Fatalf("không có người nhận: %v", err)
	}
	// identity-service lỗi: thử lại.
	h.Officers = &fakeOfficers{err: errors.New("gọi AccessService.ListOfficersForAssignment: Unavailable")}
	if err := h.Handle(context.Background(), env("privacy_request.overdue", privacyPayload())); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi tạm thời phải thử lại: %v", err)
	}
}
