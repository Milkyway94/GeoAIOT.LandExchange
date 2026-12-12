package events

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"testing"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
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

type pubRec struct{ tasks []rabbitmq.Task }

func (p *pubRec) Publish(_ context.Context, key string, t rabbitmq.Task) error {
	if key != "in_app" {
		return errors.New("chỉ in_app")
	}
	p.tasks = append(p.tasks, t)
	return nil
}

func env(name string, payload map[string]any) kafka.Envelope {
	raw, _ := json.Marshal(payload)
	return kafka.Envelope{EventID: "0193b8a4-7c1e-7d2a-9f3b-0000000000e1", EventName: name, EventVersion: 1,
		OccurredAt: time.Now(), Payload: raw}
}

func handler(c CaseRecipients) (*Handler, *pubRec) {
	p := &pubRec{}
	return &Handler{Cases: c, Publisher: p, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}, p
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
	sup, _ := dispatch.ParseTask(p.tasks[0].Body, "in_app")
	rej, _ := dispatch.ParseTask(p.tasks[2].Body, "in_app")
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
