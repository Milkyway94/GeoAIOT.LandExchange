//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"io"
	"net/http"
	"strconv"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/notification/internal/dispatch"
)

type apiResp struct {
	Data  map[string]any `json:"data"`
	Error struct {
		Code    string `json:"code"`
		Details []struct {
			Field string `json:"field"`
			Issue string `json:"issue"`
			Value any    `json:"value"`
		} `json:"details"`
	} `json:"error"`
}

// selfApproval: 403 PUBLISH_SELF_APPROVAL_FORBIDDEN kèm đúng details [{"field":"drafted_by","issue":"same_as_drafter"}]
// (docs/04 mục 1.5, QT-NW2, QT-TP2, task T4.C3).
func selfApproval(code int, r apiResp) bool {
	return code == 403 && r.Error.Code == "PUBLISH_SELF_APPROVAL_FORBIDDEN" && len(r.Error.Details) == 1 &&
		r.Error.Details[0].Field == "drafted_by" && r.Error.Details[0].Issue == "same_as_drafter"
}

func api(t *testing.T, method, path, tok, body string, hdr map[string]string) (int, apiResp) {
	t.Helper()
	var rd io.Reader
	if body != "" {
		rd = strings.NewReader(body)
	}
	req, _ := http.NewRequest(method, apiURL+path, rd)
	req.Header.Set("Authorization", "Bearer "+tok)
	for k, v := range hdr {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	var out apiResp
	_ = json.NewDecoder(resp.Body).Decode(&out)
	return resp.StatusCode, out
}

func TestSeededTemplatesPublishedWithAudit(t *testing.T) {
	ctx := context.Background()
	var published, drafts int
	if err := adminPool.QueryRow(ctx, `SELECT count(*) FILTER (WHERE status = 'published'), count(*) FILTER (WHERE status = 'draft')
		FROM notification.notification_template_version`).Scan(&published, &drafts); err != nil {
		t.Fatal(err)
	}
	if published < 5 {
		t.Fatalf("năm mẫu khởi tạo phải đã phát hành: %d", published)
	}
	// Phát hành ghi audit.entry_recorded kèm người soạn và người phát hành, job phát lên Kafka.
	waitFor(t, "audit.entry_recorded đã phát lên Kafka", 30*time.Second, func() bool {
		var n int
		_ = adminPool.QueryRow(ctx, `SELECT count(*) FROM notification.outbox_event
			WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'template.publish'
			  AND payload->'details'->>'drafted_by_officer_id' = $1 AND payload->'details'->>'published_by_officer_id' = $2
			  AND published_at IS NOT NULL`, officerAdmin, officerLeader).Scan(&n)
		return n >= 4
	})
	// Phiên bản đã phát hành không sửa được nội dung, kể cả bằng SQL trực tiếp (trigger).
	if _, err := adminPool.Exec(ctx, `UPDATE notification.notification_template_version SET title = 'x'
		WHERE template_code = 'case_state_changed' AND version_no = 1`); err == nil {
		t.Fatal("trg_ntv_content_frozen phải chặn sửa phiên bản đã phát hành")
	}
	code, r := api(t, "GET", "/api/v1/admin/templates?page_size=100", officerToken(t, "kc-owner"), "", nil)
	if code != 403 || r.Error.Code != "PERMISSION_DENIED" {
		t.Fatalf("không có template.read: %d %+v", code, r)
	}
}

func TestTemplateAdminFlow(t *testing.T) {
	ctx := context.Background()
	tpl := "itest_" + strings.ReplaceAll(uuid.NewString()[:8], "-", "")
	base := "/api/v1/admin/templates/" + tpl
	both, leader, admin := officerToken(t, "kc-both"), officerToken(t, "kc-leader"), officerToken(t, "kc-admin")
	// Đầu mục tạo qua POST /admin/templates (task T2.C3), quyền template.draft.
	header := `{"code":"` + tpl + `","name":"Mẫu kiểm thử","topic":"case_state","channels":["in_app"],"description":null}`
	if code, r := api(t, "POST", "/api/v1/admin/templates", leader, header, nil); code != 403 {
		t.Fatalf("tạo mẫu cần template.draft: %d %+v", code, r)
	}
	if code, r := api(t, "POST", "/api/v1/admin/templates", admin, header, nil); code != 201 || r.Data["code"] != tpl ||
		r.Data["status"] != "draft" || r.Data["kind"] != "notification_template" {
		t.Fatalf("tạo mẫu: %d %+v", code, r)
	}
	if code, r := api(t, "POST", "/api/v1/admin/templates", admin, header, nil); code != 409 || r.Error.Code != "CONFLICT_DUPLICATE" {
		t.Fatalf("trùng code phải 409: %d %+v", code, r)
	}
	draft := `{"title":"Hồ sơ {{case_code}}","body":"Nội dung {{case_code}}","sample_data":{"case_code":"HS-1","so_thu_tu":7}}`

	code, r := api(t, "POST", base+"/drafts", leader, draft, nil)
	if code != 403 {
		t.Fatalf("lãnh đạo không có template.draft: %d", code)
	}
	code, r = api(t, "POST", base+"/drafts", both, draft, nil)
	if code != 201 {
		t.Fatalf("tạo bản nháp: %d %+v", code, r)
	}
	draftID := r.Data["id"].(string)
	if r.Data["version"] != float64(1) || r.Data["version_no"] == nil {
		t.Fatalf("ContentTemplateVersion trả version (khoá lạc quan) cùng version_no: %+v", r.Data)
	}
	if toJSON(r.Data["placeholders"]) != `["case_code"]` || toJSON(r.Data["sample_data"]) != `{"case_code":"HS-1","so_thu_tu":7}` {
		t.Fatalf("placeholders do service tách, sample_data giữ giá trị JSON: %+v", r.Data)
	}
	if toJSON(r.Data["drafted_by"]) != `{"full_name":"Phạm Văn Soạn","id":"`+officerBoth+`","unit_name":"Văn phòng Đăng ký đất đai"}` {
		t.Fatalf("OfficerRef qua BatchGetOfficerNames: %v", r.Data["drafted_by"])
	}
	if code, r = api(t, "POST", base+"/drafts", admin, `{"title":"x","body":"y","placeholders":["a"]}`, nil); code != 400 {
		t.Fatalf("placeholders không nhận từ người soạn: %d %+v", code, r)
	}
	code, r = api(t, "POST", base+"/drafts", admin, draft, nil)
	if code != 409 || r.Error.Code != "CONFLICT_DUPLICATE" || len(r.Error.Details) == 0 || r.Error.Details[0].Value != draftID {
		t.Fatalf("bản nháp thứ hai phải 409 kèm draft_id: %d %+v", code, r)
	}
	if code, r = api(t, "PATCH", base+"/drafts/"+draftID, admin, `{"title":"Hồ sơ {{case_code}} (sửa)"}`, map[string]string{"If-Match": `"9"`}); code != 409 || r.Error.Code != "CONFLICT_STALE_VERSION" {
		t.Fatalf("If-Match cũ: %d %+v", code, r)
	}
	if code, r = api(t, "PATCH", base+"/drafts/"+draftID, admin, `{"body":"Nội dung {{Sai_Cu_Phap}}"}`, map[string]string{"If-Match": `"1"`}); code != 400 {
		t.Fatalf("cú pháp biến sai phải 400: %d %+v", code, r)
	}
	if code, r = api(t, "PATCH", base+"/drafts/"+draftID, admin, `{"title":"Hồ sơ {{case_code}} (sửa)"}`, map[string]string{"If-Match": `"1"`}); code != 200 {
		t.Fatalf("sửa bản nháp: %d %+v", code, r)
	}
	if code, r = api(t, "POST", base+"/drafts/"+draftID+"/preview", admin, `{}`, nil); code != 201 || r.Data["title"] != "Hồ sơ HS-1 (sửa)" ||
		r.Data["channel"] != "in_app" || r.Data["body"] != "Nội dung HS-1" || toJSON(r.Data["missing_placeholders"]) != `[]` {
		t.Fatalf("xem thử: %d %+v", code, r)
	}
	if code, r = api(t, "POST", base+"/drafts/"+draftID+"/preview", admin, `{"sample_data":{"khac":"x"}}`, nil); code != 400 ||
		r.Error.Code != "VALIDATION_FAILED" || len(r.Error.Details) != 1 || r.Error.Details[0].Field != "sample_data.case_code" {
		t.Fatalf("thiếu placeholder phải 400 VALIDATION_FAILED kèm details: %d %+v", code, r)
	}
	if code, r = api(t, "POST", base+"/drafts/"+draftID+"/publish", admin, `{}`, nil); code != 403 || r.Error.Code != "PERMISSION_DENIED" {
		t.Fatalf("quản trị không phát hành được: %d %+v", code, r)
	}
	if code, r = api(t, "POST", base+"/drafts/"+draftID+"/publish", both, `{}`, nil); !selfApproval(code, r) {
		t.Fatalf("người soạn tự phát hành phải 403 PUBLISH_SELF_APPROVAL_FORBIDDEN: %d %+v", code, r)
	}
	if code, r = api(t, "POST", base+"/drafts/"+draftID+"/publish", leader, `{"publish_note":"Đã duyệt"}`, nil); code != 200 || r.Data["status"] != "published" {
		t.Fatalf("phát hành: %d %+v", code, r)
	}
	if code, r = api(t, "PATCH", base+"/drafts/"+draftID, admin, `{"title":"x {{case_code}}"}`, map[string]string{"If-Match": `"3"`}); code != 422 || r.Error.Code != "CASE_INVALID_TRANSITION" {
		t.Fatalf("sửa phiên bản đã phát hành phải 422: %d %+v", code, r)
	}
	code, r = api(t, "GET", base, admin, "", nil)
	if code != 200 || r.Data["published_version_no"].(float64) != 1 || r.Data["status"] != "published" || r.Data["open_draft_id"] != nil {
		t.Fatalf("chi tiết: %d %+v", code, r)
	}

	// Gửi bằng mẫu từ bảng: dòng notification ghi template_version_no = 1.
	p := publisher(t)
	tk := dispatch.Task{SchemaVersion: 1, DedupKey: tpl + ":" + uuid.NewString() + ":a", TemplateCode: tpl, Channel: "in_app",
		Recipient: dispatch.Recipient{Kind: "officer", ID: officerOwner}, Variables: map[string]string{"case_code": "HS-2026-000999"}}
	enqueue(t, p, uuid.NewString(), tk)
	waitFor(t, "thông báo từ mẫu trong bảng", 20*time.Second, func() bool { st, _, _ := rowStatus(t, tk.DedupKey); return st == "delivered" })
	var title string
	var ver int
	if err := adminPool.QueryRow(ctx, `SELECT title, template_version_no FROM notification.notification WHERE dedup_key LIKE $1 || '%'`,
		tk.DedupKey).Scan(&title, &ver); err != nil || title != "Hồ sơ HS-2026-000999 (sửa)" || ver != 1 {
		t.Fatalf("nội dung dựng từ phiên bản 1: %q %d %v", title, ver, err)
	}
	// Kênh sms không thuộc channels của mẫu: dead letter, không ghi dòng.
	sms := tk
	sms.DedupKey, sms.Channel, sms.Address = tpl+":"+uuid.NewString()+":sms", "sms", phone
	msg := uuid.NewString()
	enqueue(t, p, msg, sms)
	deadLetter(t, msg)

	// QT-TP8: còn thông báo chờ gửi dùng phiên bản thì không thu hồi được.
	pendingID := uuid.NewString()
	if _, err := adminPool.Exec(ctx, `INSERT INTO notification.notification (id, recipient_kind, recipient_officer_id, template_code,
		template_version_no, channel, topic, title, body, status, dedup_key) VALUES ($1, 'officer', $2, $3, 1, 'in_app', 'case_state',
		't', 'b', 'queued', $4)`, pendingID, officerOwner, tpl, tpl+":pending"); err != nil {
		t.Fatal(err)
	}
	if code, r = api(t, "POST", base+"/versions/1/withdraw", leader, `{"reason":"Sai căn cứ"}`, nil); code != 422 {
		t.Fatalf("thu hồi khi còn thông báo chờ gửi: %d %+v", code, r)
	}
	if _, err := adminPool.Exec(ctx, `UPDATE notification.notification SET status = 'sent' WHERE id = $1`, pendingID); err != nil {
		t.Fatal(err)
	}
	if code, r = api(t, "POST", base+"/versions/1/withdraw", leader, `{"reason":"  "}`, nil); code != 400 {
		t.Fatalf("thu hồi thiếu lý do: %d", code)
	}
	if code, r = api(t, "POST", base+"/versions/1/withdraw", leader, `{"reason":"Sai căn cứ"}`, nil); code != 200 || r.Data["status"] != "withdrawn" {
		t.Fatalf("thu hồi: %d %+v", code, r)
	}
	if code, r = api(t, "GET", base, admin, "", nil); code != 200 {
		t.Fatalf("chi tiết sau thu hồi: %d", code)
	}
	if r.Data["status"] != "withdrawn" || r.Data["published_version_no"] != nil {
		t.Fatalf("đầu mục sau thu hồi: %+v", r.Data)
	}
	// Không còn phiên bản phát hành: tác vụ vào dead letter.
	tk2 := tk
	tk2.DedupKey = tpl + ":" + uuid.NewString() + ":b"
	msg2 := uuid.NewString()
	enqueue(t, p, msg2, tk2)
	deadLetter(t, msg2)
	var audits int
	if err := adminPool.QueryRow(ctx, `SELECT count(*) FROM notification.outbox_event WHERE payload->>'target_label' LIKE $1 || '@v1'
		AND payload->>'action_code' IN ('template.publish', 'template.withdraw')`, tpl).Scan(&audits); err != nil || audits != 2 {
		t.Fatalf("phát hành và thu hồi mỗi việc một bản ghi kiểm toán: %d %v", audits, err)
	}
}

func toJSON(v any) string {
	b, _ := json.Marshal(v)
	return string(b)
}

// revoked phát security.session_revoked; khác tự thu hồi thì revoked_by là officerLeader (tên tra qua
// BatchGetOfficerNames khác nhãn trong envelope để kiểm service dùng revoked_by).
func revoked(t *testing.T, prod *kafka.Producer, bySelf bool) string {
	t.Helper()
	id := kafka.NewEventID()
	pl := map[string]any{"sid": "s-" + id, "officer_id": officerOwner, "revoked_until": time.Now().Add(time.Hour).UTC(),
		"revoked_by_self": bySelf, "reason": "Cán bộ báo mất máy, liên hệ 0912345678"}
	if !bySelf {
		pl["revoked_by"] = officerLeader
	}
	payload, _ := json.Marshal(pl)
	actor := officerLeader
	env := kafka.Envelope{EventID: id, EventName: "security.session_revoked", EventVersion: 1, OccurredAt: time.Now().UTC(),
		AggregateType: "officer_session", AggregateID: "s-" + id, Actor: kafka.Actor{Kind: kafka.ActorOfficer, ID: &actor, Label: "Nhãn trong sự kiện"},
		Payload: payload}
	if err := prod.Publish(context.Background(), officerOwner, env); err != nil {
		t.Fatal(err)
	}
	return id
}

func TestSessionRevokedNotifiesOwnerInApp(t *testing.T) {
	prod := producer(t)
	self := revoked(t, prod, true)
	other := revoked(t, prod, false)
	key := "officer_session_revoked:" + officerOwner + ":" + other
	waitFor(t, "thông báo thu hồi phiên cho chủ tài khoản", 90*time.Second, func() bool { st, _, _ := rowStatus(t, key); return st == "delivered" })
	if _, _, n := rowStatus(t, "officer_session_revoked:"+officerOwner+":"+self); n != 0 {
		t.Fatal("tự thu hồi không báo")
	}
	code, r := api(t, "GET", "/api/v1/admin/notifications?unread_only=true", officerToken(t, "kc-owner"), "", nil)
	if code != 200 {
		t.Fatalf("hộp thư cán bộ: %d", code)
	}
	var list struct {
		Data []map[string]any `json:"data"`
	}
	req, _ := http.NewRequest("GET", apiURL+"/api/v1/admin/notifications", nil)
	req.Header.Set("Authorization", "Bearer "+officerToken(t, "kc-owner"))
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	_ = json.NewDecoder(resp.Body).Decode(&list)
	_ = resp.Body.Close()
	found := ""
	for _, it := range list.Data {
		if body, _ := it["body"].(string); strings.Contains(body, "Trần Thị Lãnh Đạo, Văn phòng Đăng ký đất đai") {
			if it["topic"] != "account_security" {
				t.Fatalf("thông báo thu hồi phiên thuộc chủ đề account_security: %v", it["topic"])
			}
			found = body
			if it["template_version_no"].(float64) != 1 {
				t.Fatalf("template_version_no: %v", it)
			}
			id := it["id"].(string)
			if c, _ := api(t, "POST", "/api/v1/admin/notifications/"+id+"/read", officerToken(t, "kc-leader"), "", nil); c != 404 {
				t.Fatalf("cán bộ khác đánh dấu phải 404: %d", c)
			}
			if c, rr := api(t, "POST", "/api/v1/admin/notifications/"+id+"/read", officerToken(t, "kc-owner"), "", nil); c != 200 || rr.Data["status"] != "read" {
				t.Fatalf("chủ tài khoản đánh dấu đã đọc: %d %+v", c, rr)
			}
		}
	}
	if found == "" || strings.Contains(found, "0912345678") || !strings.Contains(found, "Cán bộ báo mất máy") {
		t.Fatalf("nội dung phải có người thực hiện và lý do đã che số điện thoại: %q (%+v)", found, r)
	}
	tok, err := signOfficer("kc-owner", "sid-revoked")
	if err != nil {
		t.Fatal(err)
	}
	if c, _ := api(t, "GET", "/api/v1/admin/notifications", tok, "", nil); c != 401 {
		t.Fatalf("phiên đã thu hồi phải 401: %d", c)
	}
}

func TestPartitionsEnsuredAtStartup(t *testing.T) {
	var n int
	if err := adminPool.QueryRow(context.Background(), `SELECT count(*) FROM pg_inherits
		WHERE inhparent = 'notification.notification'::regclass`).Scan(&n); err != nil {
		t.Fatal(err)
	}
	// Tháng hiện tại và ba tháng kế, cộng DEFAULT (các phân vùng cũ của V001 có thể trùng tháng).
	if n < 5 {
		t.Fatalf("phân vùng notification sau khởi động: %d", n)
	}
	ahead := time.Now().AddDate(0, 3, 0)
	name := "notification_" + strconv.Itoa(ahead.Year()) + "m" + ahead.Format("01")
	var exists bool
	if err := adminPool.QueryRow(context.Background(), `SELECT EXISTS (SELECT 1 FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid
		WHERE i.inhparent = 'notification.notification'::regclass AND c.relname = $1)`, name).Scan(&exists); err != nil || !exists {
		t.Fatalf("thiếu phân vùng %s: %v", name, err)
	}
}
