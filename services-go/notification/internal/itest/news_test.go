//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"
	"github.com/jackc/pgx/v5/pgconn"
)

// publicList gọi GET /api/v1/news (không token), trả mã, header Cache-Control, data và meta.
func publicList(t *testing.T, query string) (int, string, []map[string]any, map[string]any) {
	t.Helper()
	resp, err := http.Get(apiURL + "/api/v1/news?" + query)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = resp.Body.Close() }()
	var out struct {
		Data []map[string]any `json:"data"`
		Meta map[string]any   `json:"meta"`
	}
	_ = json.NewDecoder(resp.Body).Decode(&out)
	return resp.StatusCode, resp.Header.Get("Cache-Control"), out.Data, out.Meta
}

func publicDetail(t *testing.T, slug, query string) (int, apiResp) {
	t.Helper()
	return api(t, "GET", "/api/v1/news/"+slug+query, "", "", nil)
}

func listedSlugs(data []map[string]any) []string {
	var out []string
	for _, d := range data {
		out = append(out, d["slug"].(string))
	}
	return out
}

func countPublicationLog(t *testing.T, slug, action, actedBy string) int {
	t.Helper()
	var n int
	if err := adminPool.QueryRow(context.Background(), `SELECT count(*) FROM notification.content_publication_log
		WHERE content_kind = 'news_article' AND content_ref = $1 AND action = $2::notification.content_publication_action
		  AND acted_by_officer_id = $3::uuid`, slug, action, actedBy).Scan(&n); err != nil {
		t.Fatal(err)
	}
	return n
}

// TestNewsDraftPublishWithdrawFlow: soạn (quản trị), sửa (người thứ hai), chặn người đã sửa tự phát
// hành, lãnh đạo khác phát hành; phiên bản mới; thu hồi giữ nội dung và lịch sử; nhật ký phát hành
// và audit.entry_recorded kèm cả hai người. Nội dung tin là dữ liệu giả lập.
func TestNewsDraftPublishWithdrawFlow(t *testing.T) {
	ctx := context.Background()
	admin, leader, both := officerToken(t, "kc-admin"), officerToken(t, "kc-leader"), officerToken(t, "kc-both")
	marker := strings.ReplaceAll(uuid.NewString()[:8], "-", "")
	title := "Hướng dẫn nộp hồ sơ trực tuyến (dữ liệu giả lập) " + marker
	draft := `{"category":"guide","title":"` + title + `","summary":"Tóm tắt giả lập","body":"Toàn văn giả lập, dùng cho kiểm thử."}`

	if code, r := api(t, "POST", "/api/v1/admin/news/drafts", leader, draft, nil); code != 403 || r.Error.Code != "PERMISSION_DENIED" {
		t.Fatalf("soạn tin cần news.draft: %d %+v", code, r)
	}
	code, r := api(t, "POST", "/api/v1/admin/news/drafts", admin, draft, nil)
	if code != 201 || r.Data["status"] != "draft" || r.Data["version_no"] != float64(1) {
		t.Fatalf("tạo bản nháp: %d %+v", code, r)
	}
	id, slug := r.Data["id"].(string), r.Data["slug"].(string)
	if slug != "huong-dan-nop-ho-so-truc-tuyen-du-lieu-gia-lap-"+marker {
		t.Fatalf("slug dựng từ tiêu đề: %q", slug)
	}
	if code, r := api(t, "POST", "/api/v1/admin/news/drafts", admin,
		`{"slug":"`+slug+`","category":"guide","title":"t","summary":"s","body":"b"}`, nil); code != 409 || r.Error.Code != "CONFLICT_DUPLICATE" {
		t.Fatalf("slug trùng phải 409: %d %+v", code, r)
	}
	if code, _ := publicDetail(t, slug, ""); code != 404 {
		t.Fatalf("bản nháp không mở được công khai: %d", code)
	}

	// Quản trị không phát hành được (AC-008).
	pubPath := "/api/v1/admin/news/drafts/" + id + "/publish"
	if code, r := api(t, "POST", pubPath, admin, `{}`, nil); code != 403 || r.Error.Code != "PERMISSION_DENIED" {
		t.Fatalf("quản trị phát hành: %d %+v", code, r)
	}
	// kc-both sửa bản nháp: từ đây là người đã sửa, không được phát hành (QT-NW2).
	patch := "/api/v1/admin/news/drafts/" + id
	// NewsDraftWrite (T4.C0): PATCH gửi đủ category, title, summary, body; is_pinned, attachment_keys tuỳ chọn.
	edited := `{"category":"policy","title":"` + title + `","summary":"Tóm tắt đã sửa (giả lập)","body":"Toàn văn giả lập, dùng cho kiểm thử.",` +
		`"is_pinned":true,"attachment_keys":["gia-lap/phu-luc-1.pdf"]}`
	if code, r := api(t, "PATCH", patch, both, `{"summary":"Tóm tắt đã sửa (giả lập)"}`, map[string]string{"If-Match": "1"}); code != 400 ||
		r.Error.Code != "VALIDATION_FAILED" {
		t.Fatalf("PATCH thiếu trường bắt buộc của NewsDraftWrite: %d %+v", code, r)
	}
	if code, r := api(t, "PATCH", patch, both, edited, map[string]string{"If-Match": "99"}); code != 409 ||
		r.Error.Code != "CONFLICT_STALE_VERSION" {
		t.Fatalf("If-Match cũ: %d %+v", code, r)
	}
	code, r = api(t, "PATCH", patch, both, edited, map[string]string{"If-Match": "1"})
	if code != 200 || r.Data["summary"] != "Tóm tắt đã sửa (giả lập)" || r.Data["category"] != "policy" || r.Data["version"] != float64(2) ||
		r.Data["is_pinned"] != false || r.Data["version_is_pinned"] != true || toJSON(r.Data["attachment_keys"]) != `["gia-lap/phu-luc-1.pdf"]` {
		t.Fatalf("sửa bản nháp (ghim của bản nháp chưa đổi trang công khai, QT-NW13): %d %+v", code, r)
	}
	if pinned := pinState(t, id); pinned != "article=false v1=true" {
		t.Fatalf("PATCH is_pinned ghi vào phiên bản, không vào tin: %s", pinned)
	}
	if code, r := api(t, "POST", pubPath, both, `{}`, nil); !selfApproval(code, r) {
		t.Fatalf("người đã sửa tự phát hành: %d %+v", code, r)
	}
	code, r = api(t, "POST", pubPath, leader, `{"effective_from":null,"publish_note":"Đã rà soát nội dung"}`, nil)
	if code != 200 || r.Data["status"] != "published" || r.Data["article_status"] != "published" || r.Data["published_version_no"] != float64(1) ||
		toJSON(r.Data["published_by"]) !=
			`{"full_name":"Trần Thị Lãnh Đạo","id":"`+officerLeader+`","unit_name":"Văn phòng Đăng ký đất đai"}` ||
		r.Data["is_pinned"] != true || r.Data["version_is_pinned"] != true {
		t.Fatalf("lãnh đạo phát hành (ghim có hiệu lực khi phát hành): %d %+v", code, r)
	}
	if code, r := api(t, "POST", pubPath, leader, `{}`, nil); code != 422 || r.Error.Code != "CASE_INVALID_TRANSITION" {
		t.Fatalf("phát hành lại khi không còn bản nháp: %d %+v", code, r)
	}
	// notification V007: phiên bản đã rời nháp không đổi ghim; tin published không lệch ghim của phiên bản phát hành.
	expectPinViolation(t, `UPDATE notification.news_article_version SET is_pinned = false WHERE article_id = $1::uuid AND version_no = 1`, id)
	expectPinViolation(t, `UPDATE notification.news_article SET is_pinned = false WHERE id = $1::uuid`, id)
	// Tin đã phát hành không đổi loại tin, không sửa trực tiếp (QT-NW4).
	if code, r := api(t, "PATCH", patch, both, edited, map[string]string{"If-Match": "3"}); code != 422 {
		t.Fatalf("sửa tin đã phát hành: %d %+v", code, r)
	}

	code, cache, data, meta := publicList(t, "category=policy&q="+url.QueryEscape(marker))
	if code != 200 || cache != "public, max-age=300" || len(data) != 1 || data[0]["slug"] != slug || data[0]["body"] != nil ||
		data[0]["drafted_by"] != nil || meta["total_items"] != float64(1) {
		t.Fatalf("danh sách công khai: %d %q %v %v", code, cache, data, meta)
	}
	if code, _, data, meta = publicList(t, "category=guide&q="+url.QueryEscape(marker)); len(data) != 0 ||
		meta["category_counts"].(map[string]any)["policy"] != float64(1) {
		t.Fatalf("category_counts bỏ qua lọc loại: %d %v %v", code, data, meta)
	}

	// Phiên bản 2: quản trị soạn từ bản đang phát hành; công khai vẫn là phiên bản 1 tới khi phát hành.
	v2 := `{"article_id":"` + id + `","category":"policy","title":"` + title + ` (cập nhật)","summary":"Tóm tắt đã sửa (giả lập)",` +
		`"body":"Toàn văn giả lập, dùng cho kiểm thử."`
	// Bỏ ghim tin đang phát hành là một phiên bản mới qua đủ hai bước (QT-NW13): bản nháp mang is_pinned = false,
	// trang công khai vẫn ghim tới khi phát hành.
	code, r = api(t, "POST", "/api/v1/admin/news/drafts", admin, v2+`,"is_pinned":false}`, nil)
	if code != 201 || r.Data["version_no"] != float64(2) || r.Data["summary"] != "Tóm tắt đã sửa (giả lập)" || r.Data["article_status"] != "published" ||
		r.Data["is_pinned"] != true || r.Data["version_is_pinned"] != false || toJSON(r.Data["attachment_keys"]) != `[]` {
		t.Fatalf("bản nháp phiên bản 2: %d %+v", code, r)
	}
	if pinned := pinState(t, id); pinned != "article=true v1=true v2=false" {
		t.Fatalf("bỏ ghim ở bản nháp chưa đổi trang công khai: %s", pinned)
	}
	if code, r := api(t, "POST", "/api/v1/admin/news/drafts", admin, v2+`}`, nil); code != 409 || r.Error.Code != "CONFLICT_DUPLICATE" {
		t.Fatalf("hai bản nháp mở: %d %+v", code, r)
	}
	if code, r := publicDetail(t, slug, ""); code != 200 || r.Data["version_no"] != float64(1) || r.Data["title"] != title {
		t.Fatalf("công khai vẫn phiên bản 1: %d %+v", code, r)
	}
	if code, r := api(t, "POST", pubPath, both, `{}`, nil); code != 200 || r.Data["version_no"] != float64(2) || r.Data["is_pinned"] != false ||
		r.Data["version_is_pinned"] != false {
		t.Fatalf("kc-both phát hành phiên bản 2 do quản trị soạn (bỏ ghim có hiệu lực): %d %+v", code, r)
	}
	if code, r := publicDetail(t, slug, ""); code != 200 || r.Data["version_no"] != float64(2) || len(r.Data["version_history"].([]any)) != 2 {
		t.Fatalf("chi tiết phiên bản 2: %d %+v", code, r)
	}
	if code, r := publicDetail(t, slug, "?version_no=1"); code != 200 || r.Data["title"] != title {
		t.Fatalf("mở phiên bản 1: %d %+v", code, r)
	}

	// Thu hồi: bắt buộc lý do; không xoá, đường dẫn cũ vẫn mở kèm người, lúc, lý do (AC-007, QT-NW7).
	wd := "/api/v1/admin/news/" + id + "/withdraw"
	if code, r := api(t, "POST", wd, leader, `{"reason":" "}`, nil); code != 400 {
		t.Fatalf("thu hồi thiếu lý do: %d %+v", code, r)
	}
	if code, r := api(t, "POST", wd, leader, `{"reason":"x","reason_code":"replaced"}`, nil); code != 400 {
		t.Fatalf("reason_code có giá trị phải 400 tới khi chốt CC-224: %d %+v", code, r)
	}
	if code, r := api(t, "POST", wd, leader, `{"reason":"Văn bản đã được thay thế (giả lập)","reason_code":null}`, nil); code != 200 ||
		r.Data["status"] != "withdrawn" || r.Data["article_status"] != "withdrawn" || r.Data["is_pinned"] != false {
		t.Fatalf("thu hồi: %d %+v", code, r)
	}
	if pinned := pinState(t, id); pinned != "article=false v1=true v2=false" {
		t.Fatalf("thu hồi: tin không ghim: %s", pinned)
	}
	// Tin đã thu hồi không ghim; phiên bản đã phát hành rồi thu hồi vẫn không đổi được ghim (V007).
	expectPinViolation(t, `UPDATE notification.news_article SET is_pinned = true WHERE id = $1::uuid`, id)
	expectPinViolation(t, `UPDATE notification.news_article_version SET is_pinned = true WHERE article_id = $1::uuid AND version_no = 2`, id)
	if code, r := api(t, "POST", wd, leader, `{"reason":"lần hai"}`, nil); code != 422 {
		t.Fatalf("thu hồi tin đã thu hồi: %d %+v", code, r)
	}
	if _, _, data, _ := publicList(t, "q="+url.QueryEscape(marker)); len(data) != 0 {
		t.Fatalf("tin đã thu hồi không còn trong danh sách: %v", listedSlugs(data))
	}
	code, r = publicDetail(t, slug, "")
	if code != 200 || r.Data["status"] != "withdrawn" || r.Data["withdraw_reason"] != "Văn bản đã được thay thế (giả lập)" ||
		r.Data["withdrawn_at"] == nil || toJSON(r.Data["withdrawn_by"]) == "null" {
		t.Fatalf("chi tiết tin đã thu hồi: %d %+v", code, r)
	}

	// Nhật ký phát hành: soạn, sửa, phát hành (hai lần), thu hồi; dòng published ghi cả hai người.
	for _, c := range []struct {
		action, by string
		want       int
	}{
		{"draft_created", officerAdmin, 2}, {"draft_updated", officerBoth, 1},
		{"published", officerLeader, 1}, {"published", officerBoth, 1}, {"withdrawn", officerLeader, 1},
	} {
		if n := countPublicationLog(t, slug, c.action, c.by); n != c.want {
			t.Errorf("content_publication_log %s bởi %s: %d, muốn %d", c.action, c.by, n, c.want)
		}
	}
	var linked int
	if err := adminPool.QueryRow(ctx, `SELECT count(*) FROM notification.content_publication_log l
		JOIN notification.outbox_event o ON o.aggregate_id = l.audit_log_id::text
		WHERE l.content_ref = $1 AND l.action = 'published' AND l.drafted_by_officer_id::text = $2
		  AND l.published_by_officer_id::text = $3 AND l.reason = 'Đã rà soát nội dung'
		  AND o.payload->>'action_code' = 'news.publish' AND o.payload->>'category' = 'config_change'
		  AND o.payload->'details'->>'drafted_by_officer_id' = $2 AND o.payload->'details'->>'published_by_officer_id' = $3
		  AND o.payload->'details'->'editor_officer_ids' @> to_jsonb(ARRAY[$4::text])`,
		slug, officerAdmin, officerLeader, officerBoth).Scan(&linked); err != nil {
		t.Fatal(err)
	}
	if linked != 1 {
		t.Fatalf("dòng published phải trỏ tới audit.entry_recorded kèm người soạn, người sửa, người phát hành: %d", linked)
	}
	waitFor(t, "audit.entry_recorded của tin đã phát lên Kafka", 30*time.Second, func() bool {
		var n int
		_ = adminPool.QueryRow(ctx, `SELECT count(*) FROM notification.outbox_event
			WHERE event_name = 'audit.entry_recorded' AND payload->'details'->>'slug' = $1
			  AND payload->>'action_code' IN ('news.publish', 'news.withdraw') AND published_at IS NOT NULL`, slug).Scan(&n)
		return n == 3
	})
	// Tin không xoá được: tài khoản service không có quyền DELETE; nhật ký phát hành bất biến.
	if _, err := adminPool.Exec(ctx, `UPDATE notification.content_publication_log SET reason = 'x' WHERE content_ref = $1`, slug); err == nil {
		t.Fatal("trg_cpl_immutable phải chặn sửa nhật ký phát hành")
	}

	code, r = api(t, "GET", "/api/v1/admin/news?page_size=100", admin, "", nil)
	if code != 200 {
		t.Fatalf("danh sách quản trị: %d %+v", code, r)
	}
}

// TestNewsDrafterCannotSelfPublish: người soạn có cả news.draft và news.publish vẫn bị chặn
// (AC-006), và ràng buộc chk_nav_no_self_publish chặn thêm một lần ở CSDL.
func TestNewsDrafterCannotSelfPublish(t *testing.T) {
	ctx := context.Background()
	both := officerToken(t, "kc-both")
	code, r := api(t, "POST", "/api/v1/admin/news/drafts", both,
		`{"slug":"thong-bao-gia-lap-`+strconv.FormatInt(time.Now().UnixNano(), 36)+`","category":"announcement","title":"Thông báo giả lập","summary":"Tóm tắt","body":"Toàn văn"}`, nil)
	if code != 201 {
		t.Fatalf("tạo bản nháp: %d %+v", code, r)
	}
	id := r.Data["id"].(string)
	if code, r := api(t, "POST", "/api/v1/admin/news/drafts/"+id+"/publish", both, `{"publish_note":null}`, nil); !selfApproval(code, r) {
		t.Fatalf("người soạn tự phát hành: %d %+v", code, r)
	}
	if _, err := adminPool.Exec(ctx, `UPDATE notification.news_article_version
		SET status = 'published', published_by_officer_id = drafted_by_officer_id, published_at = now()
		WHERE article_id = $1::uuid`, id); err == nil {
		t.Fatal("chk_nav_no_self_publish phải chặn ở CSDL")
	}
}

// pinState đọc news_article.is_pinned và is_pinned của từng phiên bản (QT-NW13).
func pinState(t *testing.T, articleID string) string {
	t.Helper()
	var out string
	if err := adminPool.QueryRow(context.Background(), `SELECT 'article=' || a.is_pinned || coalesce(' ' || string_agg(
		'v' || v.version_no || '=' || v.is_pinned, ' ' ORDER BY v.version_no), '')
		FROM notification.news_article a LEFT JOIN notification.news_article_version v ON v.article_id = a.id
		WHERE a.id = $1::uuid GROUP BY a.is_pinned`, articleID).Scan(&out); err != nil {
		t.Fatal(err)
	}
	return out
}

// expectPinViolation chạy câu lệnh bằng tài khoản quản trị CSDL và đòi trigger của notification V007 chặn bằng
// check_violation (QT-NW13).
func expectPinViolation(t *testing.T, sql, articleID string) {
	t.Helper()
	_, err := adminPool.Exec(context.Background(), sql, articleID)
	var pgErr *pgconn.PgError
	if !errors.As(err, &pgErr) || pgErr.Code != "23514" || !strings.Contains(pgErr.Message, "QT-NW13") {
		t.Fatalf("V007 phải chặn %q: %v", sql, err)
	}
}
