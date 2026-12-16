package events

import (
	"context"
	"encoding/json"
	"errors"
	"strings"
	"testing"

	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/template"
)

const (
	partyID   = "0193b8a4-7c1e-7d2a-9f3b-0000000000b1"
	linkedCit = "0193B8A4-7C1E-7D2A-9F3B-0000000000C9"
)

func linkedPayload() map[string]any {
	return map[string]any{"case_id": caseID, "case_code": "HS-2026-000123", "case_type": "gift", "case_party_id": partyID,
		"party_role": "donee", "citizen_id": linkedCit, "linked_at": "2026-12-14T03:00:00Z", "admin_unit_code": "31117"}
}

// countingCases đếm lời gọi Resolve: case.party_linked chỉ báo citizen_id của sự kiện, không tra các bên.
type countingCases struct{ calls int }

func (c *countingCases) Resolve(context.Context, string) (string, []string, error) {
	c.calls++
	return "HS-2026-000123", []string{c1, c2}, nil
}

func TestPartyLinkedNotifiesLinkedCitizenInApp(t *testing.T) {
	cases := &countingCases{}
	h, p := handler(cases)
	e := env("case.party_linked", linkedPayload())
	for i := 0; i < 2; i++ {
		if err := h.Handle(context.Background(), e); err != nil {
			t.Fatal(err)
		}
	}
	if cases.calls != 0 {
		t.Fatal("không tra các bên khác của hồ sơ")
	}
	if len(p.tasks) != 2 || p.keys[0] != "in_app" || p.keys[1] != "in_app" || p.tasks[0].MessageID != p.tasks[1].MessageID {
		t.Fatalf("chỉ một tác vụ in_app, message_id ổn định khi giao lại: %v", p.keys)
	}
	tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if err != nil {
		t.Fatal(err)
	}
	want := dispatch.Recipient{Kind: "citizen", ID: strings.ToLower(linkedCit)}
	if tk.Recipient != want || tk.TemplateCode != PartyLinkedTemplate || tk.CaseID == nil || *tk.CaseID != caseID ||
		tk.DedupKey != PartyLinkedTemplate+":"+partyID+":"+strings.ToLower(linkedCit) {
		t.Fatalf("tác vụ: %+v", tk)
	}
	if tk.Variables["case_code"] != "HS-2026-000123" || tk.Variables["case_type_label"] != "tặng cho" ||
		tk.Variables["party_role_label"] != "bên được tặng cho" || len(tk.Variables) != 3 {
		t.Fatalf("biến mẫu: %v", tk.Variables)
	}
	// Biến khớp mẫu khởi tạo và qua được kiểm dữ liệu cá nhân của mẫu.
	seeds, err := template.Seeds()
	if err != nil {
		t.Fatal(err)
	}
	for _, s := range seeds {
		if s.Code != PartyLinkedTemplate {
			continue
		}
		if len(s.Channels) != 1 || s.Channels[0] != "in_app" {
			t.Fatalf("mẫu chỉ có kênh trong ứng dụng: %v", s.Channels)
		}
		title, body, _, err := s.Version().Preview(tk.Variables, template.Deployment{})
		if err != nil || !strings.Contains(title+body, "HS-2026-000123") || !strings.Contains(body, "bên được tặng cho") {
			t.Fatalf("dựng nội dung: %v %q %q", err, title, body)
		}
		raw, _ := json.Marshal(tk)
		if strings.Contains(string(raw), "national_id") {
			t.Fatal("tác vụ không mang số định danh")
		}
		return
	}
	t.Fatal("thiếu mẫu khởi tạo case_party_linked")
}

func TestPartyLinkedRejectsBadPayload(t *testing.T) {
	h, p := handler(fakeCases{})
	mutations := []func(m map[string]any){
		func(m map[string]any) { m["citizen_id"] = "khong-phai-uuid" },
		func(m map[string]any) { m["case_party_id"] = "" },
		func(m map[string]any) { m["party_role"] = "buyer" },
		func(m map[string]any) { m["case_type"] = "sale" },
		func(m map[string]any) { m["case_code"] = " " },
		func(m map[string]any) { delete(m, "linked_at") },
	}
	for i, mut := range mutations {
		pl := linkedPayload()
		mut(pl)
		if err := h.Handle(context.Background(), env("case.party_linked", pl)); !retry.IsPermanent(err) {
			t.Fatalf("biến thể %d phải permanent: %v", i, err)
		}
	}
	e := env("case.party_linked", linkedPayload())
	e.EventVersion = 2
	if err := h.Handle(context.Background(), e); !retry.IsPermanent(err) {
		t.Fatalf("phiên bản lạ phải permanent: %v", err)
	}
	if len(p.tasks) != 0 {
		t.Fatal("payload sai không xếp tác vụ")
	}
	h.Templates = fakeTpl{err: errors.New("mất kết nối CSDL")}
	if err := h.Handle(context.Background(), env("case.party_linked", linkedPayload())); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi tạm thời của kho mẫu phải thử lại: %v", err)
	}
}
