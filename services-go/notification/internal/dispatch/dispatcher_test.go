package dispatch

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"strings"
	"sync"
	"testing"
	"time"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/channel"
	"gddd-cantho/services-go/notification/internal/store"
	"gddd-cantho/services-go/notification/internal/template"
)

const (
	citizenID = "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	caseID    = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"
	phone     = "0912345678"
)

type fakeStore struct {
	mu    sync.Mutex
	rows  map[string]*store.Claimed
	news  []store.New
	fails []string
}

func newFakeStore() *fakeStore { return &fakeStore{rows: map[string]*store.Claimed{}} }

func (f *fakeStore) Claim(_ context.Context, n store.New) (store.Claimed, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	if c, ok := f.rows[n.DedupKey]; ok {
		out := *c
		out.Inserted = false
		return out, nil
	}
	st := store.StatusQueued
	if n.Channel == "in_app" {
		st = store.StatusDelivered
	}
	c := &store.Claimed{ID: "0193b8a4-7c1e-7d2a-9f3b-00000000ff01", CreatedAt: time.Now(), Status: st, Inserted: true}
	f.rows[n.DedupKey] = c
	f.news = append(f.news, n)
	return *c, nil
}

func (f *fakeStore) set(c store.Claimed, status string) {
	f.mu.Lock()
	defer f.mu.Unlock()
	for _, r := range f.rows {
		if r.ID == c.ID {
			r.Status = status
		}
	}
}

func (f *fakeStore) MarkSent(_ context.Context, c store.Claimed) error {
	f.set(c, store.StatusSent)
	return nil
}

func (f *fakeStore) MarkFailed(_ context.Context, c store.Claimed, m string) error {
	f.set(c, store.StatusFailed)
	f.mu.Lock()
	f.fails = append(f.fails, m)
	f.mu.Unlock()
	return nil
}

type fakeSender struct {
	calls int
	err   error
	last  channel.Message
}

func (s *fakeSender) Send(_ context.Context, m channel.Message) (string, error) {
	s.calls++
	s.last = m
	if s.err != nil {
		return "", s.err
	}
	return "ref-1", nil
}

// fakeTemplates là bảng mẫu trong bộ nhớ: case_state_changed v1 phát hành, v2 thu hồi.
type fakeTemplates struct{ err error }

func (f fakeTemplates) ResolveTemplate(_ context.Context, code string, pinned int, at time.Time) (template.Version, error) {
	if f.err != nil {
		return template.Version{}, f.err
	}
	if code != "case_state_changed" {
		return template.Version{}, template.ErrUnknownTemplate
	}
	base := template.Version{Code: code, Topic: "case_state", Channels: []string{"in_app", "sms", "zalo", "email"},
		EffectiveFrom: time.Date(2026, 12, 12, 0, 0, 0, 0, time.UTC), Placeholders: []string{"case_code", "state_label"},
		Title: "Hồ sơ {{case_code}} chuyển trạng thái", Body: "Hồ sơ {{case_code}}: {{state_label}}.",
		ShortBody: "Sàn GDĐĐ Cần Thơ: hồ sơ {{case_code}} chuyển sang trạng thái {{state_label}}."}
	v1, v2 := base, base
	v1.VersionNo, v1.Status = 1, template.StatusPublished
	v2.VersionNo, v2.Status = 2, template.StatusWithdrawn
	return template.Pick(code, []template.Version{v1, v2}, pinned, at)
}

func newDispatcher(t *testing.T, st Store, sender channel.Sender) (*Dispatcher, *bytes.Buffer) {
	t.Helper()
	reg := fakeTemplates{}
	var buf bytes.Buffer
	logger, err := golog.New(&buf, golog.Options{Service: "notification-service", Level: "debug"})
	if err != nil {
		t.Fatal(err)
	}
	return &Dispatcher{Templates: reg, Store: st, Senders: map[string]channel.Sender{"sms": sender, "zalo": sender, "email": sender},
		Now: func() time.Time { return time.Date(2026, 12, 13, 0, 0, 0, 0, time.UTC) }, Logger: logger}, &buf
}

func task(ch, addr string) Task {
	c := caseID
	return Task{SchemaVersion: 1, DedupKey: "case_state_changed:" + caseID + ":e1", TemplateCode: "case_state_changed",
		Channel: ch, Recipient: Recipient{Kind: "citizen", ID: citizenID}, Address: addr,
		Variables: map[string]string{"case_code": "HS-2026-000123", "state_label": "Đã tiếp nhận"}, CaseID: &c}
}

func delivery(t *testing.T, tk Task, attempt int) rabbitmq.Delivery {
	t.Helper()
	b, err := json.Marshal(tk)
	if err != nil {
		t.Fatal(err)
	}
	return rabbitmq.Delivery{MessageID: "0193b8a4-7c1e-7d2a-9f3b-0000000000d1", RoutingKey: tk.Channel, Body: b, Attempt: attempt}
}

func TestDispatchSendsOnceAndLogsNoPII(t *testing.T) {
	st, snd := newFakeStore(), &fakeSender{}
	d, logs := newDispatcher(t, st, snd)
	for i := 0; i < 3; i++ {
		if err := d.Handle(context.Background(), delivery(t, task("sms", phone), 1)); err != nil {
			t.Fatal(err)
		}
	}
	if snd.calls != 1 {
		t.Fatalf("tác vụ trùng dedup_key phải gửi một lần, gửi %d", snd.calls)
	}
	if snd.last.Body != "Sàn GDĐĐ Cần Thơ: hồ sơ HS-2026-000123 chuyển sang trạng thái Đã tiếp nhận." || snd.last.Address != phone {
		t.Fatalf("SMS phải dùng short_body: %+v", snd.last)
	}
	if st.news[0].DedupKey != "case_state_changed:"+caseID+":e1:sms:"+citizenID || st.news[0].Topic != "case_state" ||
		st.news[0].TemplateVersionNo != 1 {
		t.Fatalf("dedup_key hoặc topic sai: %+v", st.news[0])
	}
	if strings.Contains(logs.String(), phone) || strings.Contains(logs.String(), "HS-2026-000123 chuyển") {
		t.Fatalf("nhật ký lộ số điện thoại hoặc nội dung: %s", logs.String())
	}
	if !strings.Contains(logs.String(), "091••••678") {
		t.Fatalf("nhật ký phải có địa chỉ đã che: %s", logs.String())
	}
}

func TestDispatchInAppNeedsNoSender(t *testing.T) {
	st := newFakeStore()
	d, _ := newDispatcher(t, st, &fakeSender{})
	d.Senders = nil
	if err := d.Handle(context.Background(), delivery(t, task("in_app", ""), 1)); err != nil {
		t.Fatal(err)
	}
	if len(st.news) != 1 || st.news[0].Body == "" || st.news[0].Channel != "in_app" {
		t.Fatalf("in_app phải ghi một dòng: %+v", st.news)
	}
}

func TestDispatchErrors(t *testing.T) {
	st := newFakeStore()
	snd := &fakeSender{err: errors.New("SMS brandname trả HTTP 503 cho 0912345678")}
	d, logs := newDispatcher(t, st, snd)
	err := d.Handle(context.Background(), delivery(t, task("sms", phone), 1))
	if err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi kênh tạm thời phải trả lỗi thường để thử lại: %v", err)
	}
	if len(st.fails) != 1 || strings.Contains(st.fails[0], phone) || strings.Contains(logs.String(), phone) {
		t.Fatalf("failure_message và nhật ký không được lộ số: %v / %s", st.fails, logs.String())
	}
	snd.err = nil
	if err := d.Handle(context.Background(), delivery(t, task("sms", phone), 2)); err != nil || snd.calls != 2 {
		t.Fatalf("lần giao lại phải gửi tiếp: %v, %d", err, snd.calls)
	}

	bad := map[string]func(*Task){
		"mẫu không có":               func(tk *Task) { tk.TemplateCode = "khong_co" },
		"biến chứa CCCD":             func(tk *Task) { tk.Variables["state_label"] = "092012345417" },
		"thiếu biến":                 func(tk *Task) { delete(tk.Variables, "state_label") },
		"kênh khác khoá định tuyến":  func(tk *Task) { tk.Channel = "zalo" },
		"địa chỉ sai":                func(tk *Task) { tk.Address = "abc" },
		"người nhận sai":             func(tk *Task) { tk.Recipient.Kind = "admin" },
		"dedup_key có số điện thoại": func(tk *Task) { tk.DedupKey = "x:0912345678" },
		"deep_link ngoài sàn":        func(tk *Task) { l := "https://x.vn"; tk.DeepLink = &l },
		"schema_version lạ":          func(tk *Task) { tk.SchemaVersion = 2 },
		"ghim phiên bản đã thu hồi":  func(tk *Task) { tk.TemplateVersion = 2 },
		"ghim phiên bản không có":    func(tk *Task) { tk.TemplateVersion = 9 },
		"variables null":             func(tk *Task) { tk.Variables = nil },
	}
	for name, mut := range bad {
		t.Run(name, func(t *testing.T) {
			tk := task("sms", phone)
			tk.DedupKey = "case_state_changed:k"
			mut(&tk)
			del := delivery(t, tk, 1)
			del.RoutingKey = "sms"
			if err := d.Handle(context.Background(), del); !retry.IsPermanent(err) {
				t.Fatalf("phải là lỗi không thử lại: %v", err)
			}
		})
	}
	del := rabbitmq.Delivery{MessageID: "x", RoutingKey: "sms", Body: []byte(`{"schema_version":1,"la":1}`)}
	if err := d.Handle(context.Background(), del); !retry.IsPermanent(err) {
		t.Fatalf("trường lạ phải permanent: %v", err)
	}
	// Lỗi đọc bảng mẫu (CSDL) là tạm thời: thử lại, không vào dead letter.
	d.Templates = fakeTemplates{err: errors.New("mất kết nối PostgreSQL")}
	if err := d.Handle(context.Background(), delivery(t, task("sms", phone), 1)); err == nil || retry.IsPermanent(err) {
		t.Fatalf("lỗi CSDL phải thử lại: %v", err)
	}
}

type fakePub struct {
	key  string
	task rabbitmq.Task
}

func (p *fakePub) Publish(_ context.Context, key string, t rabbitmq.Task) error {
	p.key, p.task = key, t
	return nil
}

func TestEnqueue(t *testing.T) {
	p := &fakePub{}
	if err := Enqueue(context.Background(), p, "0193b8a4-7c1e-7d2a-9f3b-0000000000d1", task("email", "a@b.vn")); err != nil {
		t.Fatal(err)
	}
	if p.key != "email" || p.task.Type != TaskType {
		t.Fatalf("phát sai: %+v", p)
	}
	if _, err := ParseTask(p.task.Body, "email"); err != nil {
		t.Fatalf("tác vụ đã phát phải đọc lại được: %v", err)
	}
	if err := Enqueue(context.Background(), p, "x", task("email", "")); !errors.Is(err, ErrInvalidTask) {
		t.Fatalf("tác vụ sai phải bị chặn trước khi phát: %v", err)
	}
}
