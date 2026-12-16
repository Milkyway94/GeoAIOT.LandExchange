//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"
	"github.com/twmb/franz-go/pkg/kgo"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/services-go/notification/internal/dispatch"
)

const (
	recipient = "0193b8a4-7c1e-7d2a-9f3b-0000000000c1"
	phone     = "0912345678"
	email     = "nguyen.van.a@example.vn"
)

func publisher(t *testing.T) *rabbitmq.Publisher {
	t.Helper()
	ch, err := amqpConn.Channel()
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = ch.Close() })
	p, err := rabbitmq.NewPublisher(ch)
	if err != nil {
		t.Fatal(err)
	}
	return p
}

func newTask(ch, addr, dedup string) dispatch.Task {
	return dispatch.Task{SchemaVersion: 1, DedupKey: dedup, TemplateCode: "case_state_changed", Channel: ch,
		Recipient: dispatch.Recipient{Kind: "citizen", ID: recipient}, Address: addr,
		Variables: map[string]string{"case_code": "HS-2026-000123", "state_label": "Đã tiếp nhận"}}
}

func enqueue(t *testing.T, p *rabbitmq.Publisher, msgID string, tk dispatch.Task) {
	t.Helper()
	if err := dispatch.Enqueue(context.Background(), p, msgID, tk); err != nil {
		t.Fatal(err)
	}
}

func waitFor(t *testing.T, what string, timeout time.Duration, cond func() bool) {
	t.Helper()
	for deadline := time.Now().Add(timeout); time.Now().Before(deadline); time.Sleep(150 * time.Millisecond) {
		if cond() {
			return
		}
	}
	t.Fatalf("hết thời gian chờ: %s", what)
}

func rowStatus(t *testing.T, dedup string) (status string, retries int, n int) {
	t.Helper()
	err := adminPool.QueryRow(context.Background(), `SELECT coalesce(max(status::text), ''), coalesce(max(retry_count), 0), count(*)
		FROM notification.notification WHERE dedup_key LIKE $1 || '%'`, dedup).Scan(&status, &retries, &n)
	if err != nil {
		t.Fatal(err)
	}
	return status, retries, n
}

// dedupRows đếm khoá trong notification_dedup_key và dòng notification không có template_version_no.
func dedupRows(t *testing.T, dedup string) (keys, noVersion int) {
	t.Helper()
	err := adminPool.QueryRow(context.Background(), `SELECT
		(SELECT count(*) FROM notification.notification_dedup_key WHERE dedup_key LIKE $1 || '%'),
		(SELECT count(*) FROM notification.notification WHERE dedup_key LIKE $1 || '%' AND template_version_no IS NULL)`,
		dedup).Scan(&keys, &noVersion)
	if err != nil {
		t.Fatal(err)
	}
	return keys, noVersion
}

func getJSON(t *testing.T, method, url string, out any) {
	t.Helper()
	req, _ := http.NewRequest(method, url, nil)
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	if out != nil {
		if err := json.NewDecoder(resp.Body).Decode(out); err != nil {
			t.Fatal(err)
		}
	}
}

type mockList struct {
	Data     []map[string]any `json:"data"`
	Attempts int              `json:"attempts"`
}

func mockMessages(t *testing.T, base string) mockList {
	t.Helper()
	var l mockList
	getJSON(t, "GET", base+"/mock/messages", &l)
	return l
}

func setScenario(t *testing.T, base, scenario string, failCount int) {
	t.Helper()
	req, _ := http.NewRequest("PUT", base+"/mock/scenario", strings.NewReader(fmt.Sprintf(`{"scenario":%q,"fail_count":%d}`, scenario, failCount)))
	resp, err := http.DefaultClient.Do(req)
	if err != nil || resp.StatusCode != 200 {
		t.Fatalf("đặt kịch bản: %v", err)
	}
	_ = resp.Body.Close()
}

func resetMocks(t *testing.T) {
	t.Helper()
	for _, base := range []string{zaloURL, smsURL} {
		setScenario(t, base, "normal", 0)
		getJSON(t, "DELETE", base+"/mock/messages", nil)
	}
	getJSON(t, "DELETE", mailpitAPI+"/api/v1/messages", nil)
}

// assertNoPII kiểm nhật ký của service không chứa số điện thoại, thư điện tử dạng rõ.
func assertNoPII(t *testing.T) {
	t.Helper()
	out := logs.String()
	for _, leak := range []string{phone, "84912345678", email, "nguyen.van.a"} {
		if strings.Contains(out, leak) {
			t.Errorf("nhật ký lộ %q", leak)
		}
	}
	if !strings.Contains(out, "091••••678") {
		t.Errorf("nhật ký phải ghi địa chỉ đã che")
	}
}

func TestSendsThroughEachChannelMock(t *testing.T) {
	resetMocks(t)
	p := publisher(t)
	run := uuid.NewString()
	for ch, addr := range map[string]string{"zalo": phone, "sms": phone, "email": email, "in_app": ""} {
		enqueue(t, p, uuid.NewString(), newTask(ch, addr, "case_state_changed:"+run+":"+ch))
	}
	for _, ch := range []string{"zalo", "sms", "email", "in_app"} {
		want := "sent"
		if ch == "in_app" {
			want = "delivered"
		}
		waitFor(t, "kênh "+ch+" gửi xong", 30*time.Second, func() bool {
			st, _, n := rowStatus(t, "case_state_changed:"+run+":"+ch)
			return n == 1 && st == want
		})
	}
	z := mockMessages(t, zaloURL)
	if len(z.Data) != 1 || z.Data[0]["phone"] != "84912345678" || z.Data[0]["template_id"] != "case_state_changed@v1" {
		t.Fatalf("giả lập Zalo: %+v", z)
	}
	s := mockMessages(t, smsURL)
	if len(s.Data) != 1 || s.Data[0]["to"] != phone || s.Data[0]["brandname"] != brandname ||
		s.Data[0]["text"] != "Sàn GDĐĐ Thử Nghiệm: hồ sơ HS-2026-000123 chuyển sang trạng thái Đã tiếp nhận." {
		t.Fatalf("giả lập SMS: %+v", s)
	}
	var mails struct {
		Messages []struct {
			Subject string `json:"Subject"`
			To      []struct {
				Address string `json:"Address"`
			} `json:"To"`
		} `json:"messages"`
	}
	waitFor(t, "mailpit nhận thư", 10*time.Second, func() bool {
		getJSON(t, "GET", mailpitAPI+"/api/v1/messages", &mails)
		return len(mails.Messages) == 1
	})
	if mails.Messages[0].To[0].Address != email || mails.Messages[0].Subject != "Hồ sơ HS-2026-000123 chuyển trạng thái" {
		t.Fatalf("mailpit: %+v", mails)
	}
	var body string
	if err := adminPool.QueryRow(context.Background(), `SELECT body FROM notification.notification
		WHERE dedup_key LIKE $1 || '%'`, "case_state_changed:"+run+":email").Scan(&body); err != nil {
		t.Fatal(err)
	}
	if strings.Contains(body, email) || !strings.Contains(body, "Đã tiếp nhận") {
		t.Fatalf("nội dung lưu sai hoặc chứa địa chỉ: %q", body)
	}
	assertNoPII(t)
}

func TestDuplicateTaskSentOnce(t *testing.T) {
	resetMocks(t)
	p := publisher(t)
	dedup := "case_state_changed:" + uuid.NewString() + ":dup"
	msgID := uuid.NewString()
	// Cùng message_id hai lần (giao trùng), cộng một message_id khác cùng dedup_key (nguồn phát lại).
	enqueue(t, p, msgID, newTask("sms", phone, dedup))
	enqueue(t, p, msgID, newTask("sms", phone, dedup))
	enqueue(t, p, uuid.NewString(), newTask("sms", phone, dedup))
	waitFor(t, "gửi xong", 20*time.Second, func() bool { st, _, _ := rowStatus(t, dedup); return st == "sent" })
	time.Sleep(2 * time.Second) // chờ hai bản trùng còn lại được xử lý
	if st, _, n := rowStatus(t, dedup); n != 1 || st != "sent" {
		t.Fatalf("phải đúng một dòng: %d %s", n, st)
	}
	if keys, noVer := dedupRows(t, dedup); keys != 1 || noVer != 0 {
		t.Fatalf("notification_dedup_key phải một khoá, dòng phải có template_version_no: %d %d", keys, noVer)
	}
	if s := mockMessages(t, smsURL); len(s.Data) != 1 || s.Attempts != 1 {
		t.Fatalf("SMS phải gửi đúng một lần: %d tin, %d lần gọi", len(s.Data), s.Attempts)
	}
}

// deadLetter chờ thông điệp msgID xuất hiện trong gddd.tasks.dlq.
func deadLetter(t *testing.T, msgID string) {
	t.Helper()
	ch, err := amqpConn.Channel()
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = ch.Close() }()
	waitFor(t, "thông điệp vào gddd.tasks.dlq", 60*time.Second, func() bool {
		for {
			m, ok, err := ch.Get(rabbitmq.DeadLetterQueue, false)
			if err != nil {
				t.Fatal(err)
			}
			if !ok {
				return false
			}
			_ = m.Ack(false)
			if m.MessageId == msgID {
				return true
			}
		}
	})
}

func TestChannelErrorRetriesThenDeadLetter(t *testing.T) {
	resetMocks(t)
	p := publisher(t)
	setScenario(t, smsURL, "unavailable", 0)
	dedup := "case_state_changed:" + uuid.NewString() + ":fail"
	msgID := uuid.NewString()
	enqueue(t, p, msgID, newTask("sms", phone, dedup))
	deadLetter(t, msgID)
	st, retries, n := rowStatus(t, dedup)
	if n != 1 || st != "failed" || retries != rabbitmq.DeliveryLimit+1 {
		t.Fatalf("sau 1 + 5 lần giao phải failed với retry_count 6: %s %d %d", st, retries, n)
	}
	if s := mockMessages(t, smsURL); s.Attempts != rabbitmq.DeliveryLimit+1 || len(s.Data) != 0 {
		t.Fatalf("giả lập phải nhận đúng 6 lần gọi, không tin nào: %+v", s)
	}
	var failure string
	_ = adminPool.QueryRow(context.Background(), `SELECT failure_message FROM notification.notification WHERE dedup_key LIKE $1 || '%'`, dedup).Scan(&failure)
	if !strings.Contains(failure, "503") || strings.Contains(failure, phone) {
		t.Fatalf("failure_message: %q", failure)
	}

	// Lỗi tạm thời hai lần rồi thành công: không vào dead letter.
	resetMocks(t)
	setScenario(t, smsURL, "flaky", 2)
	dedup2 := "case_state_changed:" + uuid.NewString() + ":flaky"
	enqueue(t, p, uuid.NewString(), newTask("sms", phone, dedup2))
	waitFor(t, "gửi được sau hai lần lỗi", 30*time.Second, func() bool { st, _, _ := rowStatus(t, dedup2); return st == "sent" })
	if _, retries, _ := rowStatus(t, dedup2); retries != 2 {
		t.Fatalf("retry_count phải 2, được %d", retries)
	}

	// Lỗi vĩnh viễn (nhà cung cấp từ chối): vào dead letter ngay, một lần gọi.
	resetMocks(t)
	setScenario(t, zaloURL, "rejected", 0)
	dedup3 := "case_state_changed:" + uuid.NewString() + ":rejected"
	msg3 := uuid.NewString()
	enqueue(t, p, msg3, newTask("zalo", phone, dedup3))
	deadLetter(t, msg3)
	if z := mockMessages(t, zaloURL); z.Attempts != 1 {
		t.Fatalf("lỗi vĩnh viễn không thử lại: %d lần gọi", z.Attempts)
	}
	assertNoPII(t)
}

func TestTemplateVersionPinning(t *testing.T) {
	resetMocks(t)
	p := publisher(t)
	tk := newTask("in_app", "", "case_state_changed:"+uuid.NewString()+":v1")
	tk.TemplateVersion = 1
	enqueue(t, p, uuid.NewString(), tk)
	waitFor(t, "ghim phiên bản 1", 20*time.Second, func() bool { st, _, _ := rowStatus(t, tk.DedupKey); return st == "delivered" })

	// Phiên bản chưa có: lỗi dữ liệu, vào dead letter ngay, không ghi dòng nào.
	bad := newTask("in_app", "", "case_state_changed:"+uuid.NewString()+":v9")
	bad.TemplateVersion = 9
	msg := uuid.NewString()
	enqueue(t, p, msg, bad)
	deadLetter(t, msg)
	if _, _, n := rowStatus(t, bad.DedupKey); n != 0 {
		t.Fatalf("phiên bản không có không được ghi dòng: %d", n)
	}
}

func producer(t *testing.T) *kafka.Producer {
	t.Helper()
	cl, err := kgo.NewClient(append(kafka.ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(cl.Close)
	prod, err := kafka.NewProducer(cl)
	if err != nil {
		t.Fatal(err)
	}
	return prod
}

func TestKafkaEventToInAppInbox(t *testing.T) {
	resetMocks(t)
	prod := producer(t)
	caseID := uuid.NewString()
	payload, _ := json.Marshal(map[string]any{"case_id": caseID, "case_code": "HS-2026-000777", "from_state": "submitted",
		"to_state": "received", "step_no": 2, "action_code": "receive", "reject_reason_code": nil, "current_step_due_at": nil})
	env := kafka.Envelope{EventID: kafka.NewEventID(), EventName: "case.state_changed", EventVersion: 1, OccurredAt: time.Now().UTC(),
		AggregateType: "transaction_case", AggregateID: caseID, Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "Hệ thống"},
		Payload: payload}
	for i := 0; i < 2; i++ { // phát hai lần: khử trùng theo event_id
		if err := prod.Publish(context.Background(), caseID, env); err != nil {
			t.Fatal(err)
		}
	}
	prefix := "case_state_changed:" + caseID + ":" + env.EventID
	// Hai thông báo trong ứng dụng (A, B) cộng sms, email cho A theo lựa chọn kênh của A
	// (GetCitizenContactPreferences); B không chọn kênh ngoài.
	waitFor(t, "thông báo cho hai công dân", 90*time.Second, func() bool {
		_, _, n := rowStatus(t, prefix)
		return n == 4
	})
	time.Sleep(time.Second)
	if _, _, n := rowStatus(t, prefix); n != 4 {
		t.Fatalf("phát lại sự kiện không được thêm dòng: %d", n)
	}
	var channels string
	if err := adminPool.QueryRow(context.Background(), `SELECT string_agg(channel::text || ':' || recipient_citizen_id::text, ',' ORDER BY channel, recipient_citizen_id)
		FROM notification.notification WHERE dedup_key LIKE $1 || '%'`, prefix).Scan(&channels); err != nil {
		t.Fatal(err)
	}
	if channels != "sms:"+citizenA+",email:"+citizenA+",in_app:"+citizenA+",in_app:"+citizenB {
		t.Fatalf("kênh theo lựa chọn của công dân: %s", channels)
	}
	waitFor(t, "SMS tới giả lập", 30*time.Second, func() bool {
		for _, m := range mockMessages(t, smsURL).Data {
			if m["text"] == "Sàn GDĐĐ Thử Nghiệm: hồ sơ HS-2026-000777 chuyển sang trạng thái Đã tiếp nhận." && m["to"] == phone {
				return true
			}
		}
		return false
	})

	// Hộp thư theo người nhận: A thấy thông báo của A, không đánh dấu được của B.
	var list struct {
		Data []struct {
			ID     string `json:"id"`
			Title  string `json:"title"`
			CaseID string `json:"case_id"`
		} `json:"data"`
		Meta struct {
			TotalItems int `json:"total_items"`
		} `json:"meta"`
	}
	call := func(method, path, tok string, out any) int {
		req, _ := http.NewRequest(method, apiURL+path, nil)
		req.Header.Set("Authorization", "Bearer "+tok)
		resp, err := http.DefaultClient.Do(req)
		if err != nil {
			t.Fatal(err)
		}
		defer func() { _ = resp.Body.Close() }()
		if out != nil {
			_ = json.NewDecoder(resp.Body).Decode(out)
		}
		return resp.StatusCode
	}
	tokA, tokB := citizenToken(t, "vneid-a"), citizenToken(t, "vneid-b")
	if c := call("GET", "/api/v1/notifications?unread_only=true", tokA, &list); c != 200 {
		t.Fatalf("danh sách: %d", c)
	}
	var mine string
	for _, it := range list.Data {
		if it.CaseID == caseID {
			mine = it.ID
			if it.Title != "Hồ sơ HS-2026-000777 chuyển trạng thái" {
				t.Fatalf("tiêu đề: %q", it.Title)
			}
		}
	}
	if mine == "" {
		t.Fatalf("A phải thấy thông báo của hồ sơ: %+v", list)
	}
	if c := call("POST", "/api/v1/notifications/"+mine+"/read", tokB, nil); c != 404 {
		t.Fatalf("B đánh dấu thông báo của A phải 404, được %d", c)
	}
	var read struct {
		Data struct {
			Status string `json:"status"`
		} `json:"data"`
	}
	if c := call("POST", "/api/v1/notifications/"+mine+"/read", tokA, &read); c != 200 || read.Data.Status != "read" {
		t.Fatalf("A đánh dấu đã đọc: %d %+v", c, read)
	}
	list.Data = nil
	call("GET", "/api/v1/notifications?unread_only=true", tokA, &list)
	for _, it := range list.Data {
		if it.ID == mine {
			t.Fatal("thông báo đã đọc không còn trong danh sách chưa đọc")
		}
	}
	if c := call("GET", "/api/v1/notifications", "sai", nil); c != 401 {
		t.Fatalf("token sai phải 401: %d", c)
	}
	if c := call("GET", "/api/v1/notifications", citizenToken(t, "vneid-khong-co"), nil); c != 401 {
		t.Fatalf("công dân chưa có ở identity-service phải 401: %d", c)
	}
	assertNoPII(t)
}
