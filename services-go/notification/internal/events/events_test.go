package events

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"strings"
	"testing"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/template"
)

const (
	caseID = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"
	c1     = "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	c2     = "0193b8a4-7c1e-7d2a-9f3b-0000000000c2"
)

type fakeCases struct{ err error }

func (f fakeCases) Resolve(context.Context, string) (string, []string, error) {
	return "HS-2026-000123", []string{c1, c2}, f.err
}

type pubRec struct {
	tasks []rabbitmq.Task
	keys  []string
}

func (p *pubRec) Publish(_ context.Context, key string, t rabbitmq.Task) error {
	p.tasks = append(p.tasks, t)
	p.keys = append(p.keys, key)
	return nil
}

// inApp lọc các tác vụ in_app.
func (p *pubRec) inApp() []rabbitmq.Task {
	var out []rabbitmq.Task
	for i, k := range p.keys {
		if k == "in_app" {
			out = append(out, p.tasks[i])
		}
	}
	return out
}

// fakeContacts: không có lựa chọn kênh ngoài trừ khi cấu hình.
type fakeContacts struct {
	m   map[string]identity.Contact
	err error
}

func (f fakeContacts) ContactOf(_ context.Context, id string) (identity.Contact, error) {
	if f.err != nil {
		return identity.Contact{}, f.err
	}
	c, ok := f.m[id]
	if !ok {
		return identity.Contact{}, identity.ErrNotFound
	}
	return c, nil
}

type fakeTpl struct{ err error }

func (f fakeTpl) TemplateTopic(_ context.Context, code string) (string, []string, error) {
	if f.err != nil {
		return "", nil, f.err
	}
	if code == "supplement_requested" {
		return "supplement", []string{"in_app", "sms", "zalo", "email"}, nil
	}
	return "case_state", []string{"in_app", "sms", "zalo", "email"}, nil
}

func env(name string, payload map[string]any) kafka.Envelope {
	raw, _ := json.Marshal(payload)
	return kafka.Envelope{EventID: "0193b8a4-7c1e-7d2a-9f3b-0000000000e1", EventName: name, EventVersion: 1,
		OccurredAt: time.Now(), Payload: raw}
}

func handler(c CaseRecipients) (*Handler, *pubRec) {
	p := &pubRec{}
	return &Handler{Cases: c, Contacts: fakeContacts{}, Templates: fakeTpl{}, Publisher: p,
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}, p
}

func TestStateChangedFansOutInApp(t *testing.T) {
	h, p := handler(fakeCases{})
	e := env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})
	for i := 0; i < 2; i++ {
		if err := h.Handle(context.Background(), e); err != nil {
			t.Fatal(err)
		}
	}
	if len(p.tasks) != 4 || p.tasks[0].MessageID != p.tasks[2].MessageID || p.tasks[0].MessageID == p.tasks[1].MessageID {
		t.Fatalf("mỗi công dân một tác vụ, message_id ổn định khi phát lại: %+v", p.tasks)
	}
	tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if err != nil {
		t.Fatal(err)
	}
	if tk.Variables["state_label"] != "Đã tiếp nhận" || tk.Variables["case_code"] != "HS-2026-000123" || tk.Recipient.ID != c1 {
		t.Fatalf("tác vụ sai: %+v", tk)
	}
}

func TestSupplementAndRejectedUseLocalDates(t *testing.T) {
	h, p := handler(fakeCases{})
	// 2026-12-27T18:00Z là 28/12/2026 giờ Việt Nam.
	if err := h.Handle(context.Background(), env("case.supplement_requested", map[string]any{"case_id": caseID,
		"supplement_request_id": c1, "requested_document_types": []string{"x"}, "due_at": "2026-12-27T18:00:00Z"})); err != nil {
		t.Fatal(err)
	}
	if err := h.Handle(context.Background(), env("case.rejected", map[string]any{"case_id": caseID, "reject_reason_code": "R1",
		"legal_basis": "Điều 45 Luật Đất đai 2024", "appeal_deadline_at": "2027-01-11T17:30:00Z"})); err != nil {
		t.Fatal(err)
	}
	sup, _ := dispatch.ParseTask(p.inApp()[0].Body, "in_app")
	rej, _ := dispatch.ParseTask(p.inApp()[2].Body, "in_app")
	if sup.Variables["due_date"] != "28/12/2026" || sup.TemplateCode != "supplement_requested" {
		t.Fatalf("supplement: %+v", sup)
	}
	if rej.Variables["appeal_deadline"] != "12/01/2027" || rej.Variables["legal_basis"] != "Điều 45 Luật Đất đai 2024" {
		t.Fatalf("rejected: %+v", rej)
	}
}

func TestIgnoredAndInvalidEvents(t *testing.T) {
	h, p := handler(fakeCases{})
	for _, e := range []kafka.Envelope{
		env("case.created", map[string]any{"case_id": caseID}),
		env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "rejected"}),
		env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "awaiting_supplement"}),
		env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "draft"}),
	} {
		if err := h.Handle(context.Background(), e); err != nil {
			t.Fatal(err)
		}
	}
	if len(p.tasks) != 0 {
		t.Fatalf("không được xếp tác vụ: %d", len(p.tasks))
	}
	bad := []kafka.Envelope{
		env("case.state_changed", map[string]any{"case_id": "x", "to_state": "received"}),
		env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "district_review"}),
		env("case.rejected", map[string]any{"case_id": caseID}),
		env("case.rejected", map[string]any{"case_id": caseID, "legal_basis": "liên hệ 0912345678", "appeal_deadline_at": "2027-01-11T17:30:00Z"}),
	}
	v2 := env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})
	v2.EventVersion = 2
	bad = append(bad, v2)
	for i, e := range bad {
		if err := h.Handle(context.Background(), e); !retry.IsPermanent(err) {
			t.Errorf("sự kiện sai %d phải permanent: %v", i, err)
		}
	}
	h2, _ := handler(fakeCases{err: ErrCaseNotFound})
	if err := h2.Handle(context.Background(), env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})); !retry.IsPermanent(err) {
		t.Fatalf("không có hồ sơ phải permanent: %v", err)
	}
	h3, _ := handler(fakeCases{err: errors.New("mất kết nối")})
	if err := h3.Handle(context.Background(), env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi gRPC phải thử lại: %v", err)
	}
}

func TestExternalChannelsFollowCitizenChoice(t *testing.T) {
	h, p := handler(fakeCases{})
	h.Contacts = fakeContacts{m: map[string]identity.Contact{
		// c1 chọn sms và email cho chủ đề case_state; zalo không chọn.
		c1: {Active: true, Channels: []string{"in_app", "sms", "email"}, Topics: []string{"case_state"}, Phone: "0912345678", Email: "a@b.vn"},
		// c2 chọn sms nhưng chỉ cho chủ đề supplement.
		c2: {Active: true, Channels: []string{"sms"}, Topics: []string{"supplement"}, Phone: "0987654321"},
	}}
	if err := h.Handle(context.Background(), env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})); err != nil {
		t.Fatal(err)
	}
	got := map[string]string{}
	for i, k := range p.keys {
		tk, err := dispatch.ParseTask(p.tasks[i].Body, k)
		if err != nil {
			t.Fatal(err)
		}
		got[tk.Recipient.ID+"/"+k] = tk.Address
	}
	want := map[string]string{c1 + "/in_app": "", c1 + "/sms": "0912345678", c1 + "/email": "a@b.vn", c2 + "/in_app": ""}
	if len(got) != len(want) {
		t.Fatalf("tác vụ: %v", got)
	}
	for k, v := range want {
		if got[k] != v {
			t.Fatalf("%s: %q (toàn bộ %v)", k, got[k], got)
		}
	}
	// Chủ đề supplement: c2 nhận sms.
	p.tasks, p.keys = nil, nil
	if err := h.Handle(context.Background(), env("case.supplement_requested", map[string]any{"case_id": caseID, "due_at": "2026-12-27T18:00:00Z"})); err != nil {
		t.Fatal(err)
	}
	if len(p.keys) != 3 {
		t.Fatalf("supplement: in_app cho hai người, sms cho c2: %v", p.keys)
	}

	// Tài khoản khoá, địa chỉ thiếu, không có ở identity-service: chỉ in_app.
	for name, c := range map[string]fakeContacts{
		"khoá":      {m: map[string]identity.Contact{c1: {Active: false, Channels: []string{"sms"}, Topics: []string{"case_state"}, Phone: "0912345678"}}},
		"thiếu số":  {m: map[string]identity.Contact{c1: {Active: true, Channels: []string{"sms", "zalo"}, Topics: []string{"case_state"}}}},
		"không có":  {},
		"email sai": {m: map[string]identity.Contact{c1: {Active: true, Channels: []string{"email"}, Topics: []string{"case_state"}, Email: "khong-hop-le"}}},
	} {
		h.Contacts, p.tasks, p.keys = c, nil, nil
		if err := h.Handle(context.Background(), env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})); err != nil {
			t.Fatalf("%s: %v", name, err)
		}
		if len(p.inApp()) != 2 || len(p.keys) != 2 {
			t.Fatalf("%s: chỉ in_app: %v", name, p.keys)
		}
	}
	// identity-service lỗi: thử lại; mẫu không có: dead letter.
	h.Contacts = fakeContacts{err: errors.New("Unavailable")}
	if err := h.Handle(context.Background(), env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi identity-service phải thử lại: %v", err)
	}
	h.Contacts, h.Templates = fakeContacts{}, fakeTpl{err: template.ErrUnknownTemplate}
	if err := h.Handle(context.Background(), env("case.state_changed", map[string]any{"case_id": caseID, "to_state": "received"})); !retry.IsPermanent(err) {
		t.Fatalf("mẫu không có phải permanent: %v", err)
	}
}

func revokedEnv(bySelf bool, reason any, label string) kafka.Envelope {
	e := env("security.session_revoked", map[string]any{"sid": "s-1", "officer_id": "0193B8A4-7C1E-7D2A-9F3B-0000000000E1",
		"revoked_until": "2026-12-13T10:00:00Z", "revoked_by_self": bySelf, "reason": reason})
	e.OccurredAt = time.Date(2026, 12, 9, 7, 10, 0, 0, time.UTC)
	e.Actor = kafka.Actor{Kind: kafka.ActorOfficer, Label: label}
	return e
}

func TestSessionRevokedNotifiesOwner(t *testing.T) {
	h, p := handler(fakeCases{})
	if err := h.Handle(context.Background(), revokedEnv(true, nil, "Chính chủ")); err != nil || len(p.tasks) != 0 {
		t.Fatalf("tự thu hồi không báo: %v %d", err, len(p.tasks))
	}
	e := revokedEnv(false, "Mất máy, gọi 0912345678 để xác minh", "Nguyễn Văn Lãnh Đạo")
	for i := 0; i < 2; i++ {
		if err := h.Handle(context.Background(), e); err != nil {
			t.Fatal(err)
		}
	}
	if len(p.tasks) != 2 || p.keys[0] != "in_app" || p.tasks[0].MessageID != p.tasks[1].MessageID {
		t.Fatalf("một tác vụ in_app, message_id ổn định: %v", p.keys)
	}
	tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if err != nil {
		t.Fatal(err)
	}
	if tk.Recipient != (dispatch.Recipient{Kind: "officer", ID: "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"}) ||
		tk.TemplateCode != SessionRevokedTemplate || tk.Variables["actor_label"] != "Nguyễn Văn Lãnh Đạo" ||
		tk.Variables["revoked_at"] != "14:10 09/12/2026" {
		t.Fatalf("tác vụ: %+v", tk)
	}
	if strings.Contains(tk.Variables["reason"], "0912345678") || !strings.HasPrefix(tk.Variables["reason"], "Mất máy") {
		t.Fatalf("lý do phải che số điện thoại: %q", tk.Variables["reason"])
	}
	v := template.Version{Code: SessionRevokedTemplate, VersionNo: 1, Channels: []string{"in_app"},
		Placeholders: []string{"actor_label", "revoked_at", "reason"}, Title: "x", Body: "{{actor_label}} {{revoked_at}} {{reason}}"}
	if _, err := v.Render("in_app", tk.Variables, template.Deployment{}); err != nil {
		t.Fatalf("biến phải qua được kiểm mẫu (không dữ liệu cá nhân): %v", err)
	}
	p.tasks, p.keys = nil, nil
	if err := h.Handle(context.Background(), revokedEnv(false, nil, "identity-service")); err != nil {
		t.Fatal(err)
	}
	tk, _ = dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if tk.Variables["reason"] != noReason {
		t.Fatalf("không có lý do: %q", tk.Variables["reason"])
	}
	bad := env("security.session_revoked", map[string]any{"sid": "s-1", "officer_id": "x", "revoked_until": "2026-12-13T10:00:00Z", "revoked_by_self": false})
	if err := h.Handle(context.Background(), bad); !retry.IsPermanent(err) {
		t.Fatalf("payload sai phải permanent: %v", err)
	}
	if err := h.Handle(context.Background(), env("security.alert_raised", map[string]any{})); err != nil {
		t.Fatalf("sự kiện khác trên topic security bỏ qua: %v", err)
	}
}

type fakeNames struct {
	m   map[string]identity.OfficerName
	err error
	got []string
}

func (f *fakeNames) OfficerNames(_ context.Context, ids []string) (map[string]identity.OfficerName, error) {
	f.got = append(f.got, ids...)
	return f.m, f.err
}

const revoker = "0193b8a4-7c1e-7d2a-9f3b-0000000000e9"

func revokedByEnv(by any) kafka.Envelope {
	e := revokedEnv(false, "Báo mất máy", "Nhãn trong envelope")
	var pl map[string]any
	_ = json.Unmarshal(e.Payload, &pl)
	pl["revoked_by"] = by
	e.Payload, _ = json.Marshal(pl)
	return e
}

func TestSessionRevokedUsesRevokedBy(t *testing.T) {
	h, p := handler(fakeCases{})
	names := &fakeNames{m: map[string]identity.OfficerName{revoker: {ID: revoker, FullName: "Trần Thị Lãnh Đạo", UnitName: "Chi nhánh Ninh Kiều"}}}
	h.Names = names
	if err := h.Handle(context.Background(), revokedByEnv(strings.ToUpper(revoker))); err != nil {
		t.Fatal(err)
	}
	tk, err := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	if err != nil {
		t.Fatal(err)
	}
	if tk.Variables["actor_label"] != "Trần Thị Lãnh Đạo, Chi nhánh Ninh Kiều" || len(names.got) != 1 || names.got[0] != revoker {
		t.Fatalf("có revoked_by thì nhãn là họ tên, đơn vị tra qua BatchGetOfficerNames: %q %v", tk.Variables["actor_label"], names.got)
	}
	// Không tìm thấy, lỗi tra tên, revoked_by null: dùng actor.label, vẫn báo.
	for name, n := range map[string]*fakeNames{"không có": {m: map[string]identity.OfficerName{}}, "lỗi": {err: errors.New("Unavailable")}} {
		h.Names, p.tasks, p.keys = n, nil, nil
		if err := h.Handle(context.Background(), revokedByEnv(revoker)); err != nil || len(p.tasks) != 1 {
			t.Fatalf("%s: %v %d", name, err, len(p.tasks))
		}
		tk, _ = dispatch.ParseTask(p.tasks[0].Body, "in_app")
		if tk.Variables["actor_label"] != "Nhãn trong envelope" {
			t.Errorf("%s: %q", name, tk.Variables["actor_label"])
		}
	}
	h.Names, p.tasks, p.keys = names, nil, nil
	names.got = nil
	if err := h.Handle(context.Background(), revokedByEnv(nil)); err != nil || len(p.tasks) != 1 || len(names.got) != 0 {
		t.Fatalf("revoked_by null: không tra tên: %v %d %v", err, len(p.tasks), names.got)
	}
	p.tasks, p.keys = nil, nil
	if err := h.Handle(context.Background(), revokedByEnv("0193b8a4-7c1e-7d2a-9f3b-0000000000e1")); err != nil || len(p.tasks) != 0 {
		t.Fatalf("revoked_by là chính chủ tài khoản thì không báo: %v %d", err, len(p.tasks))
	}
	if err := h.Handle(context.Background(), revokedByEnv("khong-phai-uuid")); !retry.IsPermanent(err) {
		t.Fatalf("revoked_by sai dạng phải permanent: %v", err)
	}
}

// fakeSecurityTpl: mẫu thuộc chủ đề account_security, có kênh ngoài.
type fakeSecurityTpl struct{}

func (fakeSecurityTpl) TemplateTopic(context.Context, string) (string, []string, error) {
	return template.TopicAccountSecurity, []string{"in_app", "sms"}, nil
}

func TestMandatoryTopicIgnoresTopicChoice(t *testing.T) {
	h, _ := handler(fakeCases{})
	h.Templates = fakeSecurityTpl{}
	h.Contacts = fakeContacts{m: map[string]identity.Contact{c1: {Active: true, Channels: []string{"in_app", "sms"},
		Topics: []string{"case_state"}, Phone: "0912345678"}}}
	addrs, err := h.externalAddresses(context.Background(), c1, template.TopicAccountSecurity, []string{"in_app", "sms"})
	if err != nil || addrs["sms"] != "0912345678" {
		t.Fatalf("account_security không tắt được bằng notification_topics: %v %v", addrs, err)
	}
	addrs, _ = h.externalAddresses(context.Background(), c1, "financial", []string{"in_app", "sms"})
	if len(addrs) != 0 {
		t.Fatalf("chủ đề thường vẫn theo lựa chọn: %v", addrs)
	}
}
