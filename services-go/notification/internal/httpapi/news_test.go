package httpapi

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"testing"
	"time"

	"gddd-cantho/services-go/notification/internal/outbox"
	"gddd-cantho/services-go/notification/internal/store"
)

const articleID = "0193b8a4-7c1e-7d2a-9f3b-0000000000a1"

// fakeNews ghi lại tham số và trả lỗi cấu hình sẵn. Nội dung là dữ liệu giả lập.
type fakeNews struct {
	err        error
	gotIn      store.NewsDraftInput
	gotBy      outbox.Officer
	gotIfMatch int
	gotNote    string
	gotFilter  store.PublicNewsFilter
	gotVersion int
	public     store.PublicNews
}

func sampleEntry() store.NewsEntry {
	pub := time.Date(2026, 12, 1, 3, 0, 0, 0, time.UTC)
	by := other
	n := 1
	return store.NewsEntry{
		Article: store.NewsArticle{ID: articleID, Slug: "tin-gia-lap", Category: "guide", Status: "published",
			PublishedVersionNo: &n, PublishedAt: &pub, IsPinned: true, Version: 3},
		Version: store.NewsVersion{ID: draftID, ArticleID: articleID, VersionNo: 1, Title: "Tin giả lập",
			Summary: "Tóm tắt giả lập", Body: "Toàn văn giả lập", Status: "published", DraftedBy: officer,
			PublishedBy: &by, PublishedAt: &pub, AttachmentKeys: []string{"doc/a.pdf"}, IsPinned: true, Version: 2},
	}
}

func (f *fakeNews) ListNewsAdmin(context.Context, int, int) ([]store.NewsEntry, int, error) {
	return []store.NewsEntry{sampleEntry()}, 1, f.err
}

func (f *fakeNews) CreateNewsDraft(_ context.Context, by outbox.Officer, in store.NewsDraftInput, _ time.Time) (store.NewsEntry, error) {
	f.gotIn, f.gotBy = in, by
	return sampleEntry(), f.err
}

func (f *fakeNews) UpdateNewsDraft(_ context.Context, _ string, ifMatch int, by outbox.Officer, in store.NewsDraftInput, _ time.Time) (store.NewsEntry, error) {
	f.gotIn, f.gotBy, f.gotIfMatch = in, by, ifMatch
	return sampleEntry(), f.err
}

func (f *fakeNews) PublishNews(_ context.Context, _ string, by outbox.Officer, note string, _ time.Time) (store.NewsEntry, error) {
	f.gotBy, f.gotNote = by, note
	return sampleEntry(), f.err
}

func (f *fakeNews) WithdrawNews(_ context.Context, _ string, by outbox.Officer, reason string, _ time.Time) (store.NewsEntry, error) {
	f.gotBy, f.gotNote = by, reason
	return sampleEntry(), f.err
}

func (f *fakeNews) ListPublishedNews(_ context.Context, flt store.PublicNewsFilter, _, _ int) ([]store.NewsEntry, int, map[string]int, error) {
	f.gotFilter = flt
	return []store.NewsEntry{sampleEntry()}, 1, map[string]int{"policy": 0, "guide": 1, "announcement": 0, "price_notice": 0}, f.err
}

func (f *fakeNews) PublishedNews(_ context.Context, _ string, versionNo int) (store.PublicNews, error) {
	f.gotVersion = versionNo
	return f.public, f.err
}

func newsServer(t *testing.T, fn *fakeNews) *httptest.Server {
	t.Helper()
	dir := fakeDirectory{perms: map[string][]string{
		"admin":  {"news.draft"},
		"leader": {"news.draft", "news.publish"},
		"recv":   {"news.read_public"},
	}}
	h := &Handler{Inbox: &fakeInbox{}, News: fn, Citizen: fakeVerifier{}, Officer: fakeVerifier{}, Directory: dir,
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Now:    func() time.Time { return time.Date(2026, 12, 13, 8, 0, 0, 0, time.UTC) }}
	ts := httptest.NewServer(h.Routes())
	t.Cleanup(ts.Close)
	return ts
}

func TestNewsPermissions(t *testing.T) {
	ts := newsServer(t, &fakeNews{})
	draft := `{"category":"guide","title":"Tin giả lập","summary":"Tóm tắt","body":"Toàn văn"}`
	cases := []struct {
		name, method, path, tok, body string
		want                          int
	}{
		{"không token", "GET", "/api/v1/admin/news", "", "", 401},
		{"thiếu news.draft", "GET", "/api/v1/admin/news", "recv", "", 403},
		{"quản trị xem danh sách", "GET", "/api/v1/admin/news", "admin", "", 200},
		{"quản trị soạn", "POST", "/api/v1/admin/news/drafts", "admin", draft, 201},
		{"quản trị không phát hành (AC-008)", "POST", "/api/v1/admin/news/drafts/" + articleID + "/publish", "admin", `{}`, 403},
		{"quản trị không thu hồi", "POST", "/api/v1/admin/news/" + articleID + "/withdraw", "admin", `{"reason":"x"}`, 403},
		{"lãnh đạo phát hành", "POST", "/api/v1/admin/news/drafts/" + articleID + "/publish", "leader", `{}`, 200},
		{"công khai không cần token", "GET", "/api/v1/news", "", "", 200},
	}
	for _, c := range cases {
		code, m := doBody(t, ts, c.method, c.path, c.tok, c.body, nil)
		if code != c.want {
			t.Errorf("%s: %d %v", c.name, code, m)
		}
	}
}

func TestNewsDraftValidation(t *testing.T) {
	fn := &fakeNews{}
	ts := newsServer(t, fn)
	cases := []struct{ name, body, field string }{
		{"thiếu category", `{"title":"t","summary":"s","body":"b"}`, "category"},
		{"category lạ", `{"category":"auction","title":"t","summary":"s","body":"b"}`, "category"},
		{"thiếu body", `{"category":"guide","title":"t","summary":"s"}`, "body"},
		{"slug sai", `{"slug":"Có Dấu","category":"guide","title":"t","summary":"s","body":"b"}`, "slug"},
		{"article_id sai", `{"article_id":"x","category":"guide","title":"t","summary":"s","body":"b"}`, "article_id"},
		{"phiên bản mới vẫn đủ trường (NewsDraftWrite.required)", `{"article_id":"` + articleID + `"}`, "category"},
		{"attachment_keys rỗng", `{"category":"guide","title":"t","summary":"s","body":"b","attachment_keys":[""]}`, "attachment_keys"},
		{"attachment_keys trùng", `{"category":"guide","title":"t","summary":"s","body":"b","attachment_keys":["k","k"]}`, "attachment_keys"},
	}
	for _, c := range cases {
		code, m := doBody(t, ts, "POST", "/api/v1/admin/news/drafts", "admin", c.body, nil)
		if code != 400 || errCode(m) != "VALIDATION_FAILED" || !hasField(m, c.field) {
			t.Errorf("%s: %d %v", c.name, code, m)
		}
	}
	// Không có cờ phát hành trên endpoint soạn (QT-NW1): trường lạ trả 400.
	if code, _ := doBody(t, ts, "POST", "/api/v1/admin/news/drafts", "admin",
		`{"category":"guide","title":"t","summary":"s","body":"b","publish":true}`, nil); code != 400 {
		t.Fatalf("publish trên endpoint soạn phải 400: %d", code)
	}
	// is_pinned, attachment_keys là trường của NewsDraftWrite (T4.C0): không phải trường lạ.
	if code, m := doBody(t, ts, "POST", "/api/v1/admin/news/drafts", "admin", `{"article_id":"`+articleID+
		`","category":"guide","title":"t","summary":"s","body":"b","is_pinned":true,"attachment_keys":["doc/a.pdf","doc/b.pdf"]}`, nil); code != 201 {
		t.Fatalf("bản nháp phiên bản mới: %d %v", code, m)
	}
	if fn.gotIn.ArticleID == nil || *fn.gotIn.ArticleID != articleID || fn.gotBy.ID != officer || fn.gotBy.SessionID != "sid-admin" ||
		fn.gotIn.IsPinned == nil || !*fn.gotIn.IsPinned || len(fn.gotIn.AttachmentKeys) != 2 || fn.gotIn.AttachmentKeys[1] != "doc/b.pdf" {
		t.Fatalf("tham số chuyển xuống store: %+v %+v", fn.gotIn, fn.gotBy)
	}
	// attachment_keys vắng thì rỗng (không nil), is_pinned vắng thì giữ (nil).
	if code, _ := doBody(t, ts, "POST", "/api/v1/admin/news/drafts", "admin", `{"category":"guide","title":"t","summary":"s","body":"b"}`, nil); code != 201 ||
		fn.gotIn.AttachmentKeys == nil || len(fn.gotIn.AttachmentKeys) != 0 || fn.gotIn.IsPinned != nil {
		t.Fatalf("mặc định: %d %+v", code, fn.gotIn)
	}
}

func hasField(m map[string]any, field string) bool {
	e, _ := m["error"].(map[string]any)
	ds, _ := e["details"].([]any)
	for _, d := range ds {
		if dm, _ := d.(map[string]any); dm["field"] == field {
			return true
		}
	}
	return false
}

func TestNewsUpdateDraft(t *testing.T) {
	fn := &fakeNews{}
	ts := newsServer(t, fn)
	path := "/api/v1/admin/news/drafts/" + articleID
	full := `{"category":"guide","title":"Mới","summary":"s","body":"b","attachment_keys":["doc/a.pdf"]}`
	if code, m := doBody(t, ts, "PATCH", path, "admin", full, nil); code != 400 || !hasField(m, "If-Match") {
		t.Fatalf("thiếu If-Match: %d %v", code, m)
	}
	if code, _ := doBody(t, ts, "PATCH", path, "admin", `{}`, map[string]string{"If-Match": `"2"`}); code != 400 {
		t.Fatalf("thân rỗng trường: %d", code)
	}
	// NewsDraftWrite: category, title, summary, body bắt buộc ở cả PATCH.
	if code, m := doBody(t, ts, "PATCH", path, "admin", `{"title":"Mới"}`, map[string]string{"If-Match": `"2"`}); code != 400 || !hasField(m, "category") {
		t.Fatalf("PATCH thiếu trường bắt buộc: %d %v", code, m)
	}
	if code, _ := doBody(t, ts, "PATCH", path, "admin", `{"category":"guide","title":"t","summary":"s","body":"b","status":"published"}`,
		map[string]string{"If-Match": `"2"`}); code != 400 {
		t.Fatalf("trường lạ phải 400: %d", code)
	}
	if code, _ := doBody(t, ts, "PATCH", path, "admin", `{"article_id":"`+articleID+`"}`, map[string]string{"If-Match": "2"}); code != 400 {
		t.Fatalf("article_id khi sửa: %d", code)
	}
	if code, _ := doBody(t, ts, "PATCH", "/api/v1/admin/news/drafts/khong-phai-uuid", "admin", full, map[string]string{"If-Match": "2"}); code != 404 {
		t.Fatalf("id sai dạng: %d", code)
	}
	code, m := doBody(t, ts, "PATCH", path, "admin", full, map[string]string{"If-Match": `W/"2"`})
	if code != 200 || fn.gotIfMatch != 2 || *fn.gotIn.Title != "Mới" || len(fn.gotIn.AttachmentKeys) != 1 {
		t.Fatalf("sửa bản nháp: %d %v %+v", code, m, fn.gotIn)
	}
	data := m["data"].(map[string]any)
	keys, _ := data["attachment_keys"].([]any)
	if data["article_status"] != "published" || data["body"] != "Toàn văn giả lập" || data["published_version_no"] != float64(1) ||
		data["is_pinned"] != true || data["version_is_pinned"] != true || len(keys) != 1 || keys[0] != "doc/a.pdf" {
		t.Fatalf("NewsItem quản trị: %v", data)
	}
}

// TestNewsItemPinFields: ở /admin/news** is_pinned là ghim đang hiển thị công khai (news_article), version_is_pinned
// là ghim của phiên bản trả về (news_article_version); vùng công khai không có hai trường quản trị (QT-NW9, QT-NW13,
// task T4.C3).
func TestNewsItemPinFields(t *testing.T) {
	e := sampleEntry()
	e.Version.VersionNo, e.Version.Status, e.Version.IsPinned = 2, "draft", false
	e.Version.PublishedBy, e.Version.PublishedAt = nil, nil
	out := newsJSON(e, refs{}, false, true)
	if out["is_pinned"] != true || out["version_is_pinned"] != false || out["status"] != "draft" || out["article_status"] != "published" {
		t.Fatalf("bản nháp bỏ ghim của tin đang ghim: %v", out)
	}
	e.Article.IsPinned, e.Version.IsPinned = false, true
	if out := newsJSON(e, refs{}, false, true); out["is_pinned"] != false || out["version_is_pinned"] != true {
		t.Fatalf("bản nháp ghim của tin chưa ghim: %v", out)
	}
	pub := newsJSON(sampleEntry(), refs{}, true, false)
	for _, k := range []string{"is_pinned", "version_is_pinned", "article_status", "published_version_no", "attachment_keys"} {
		if _, ok := pub[k]; ok {
			t.Errorf("vùng công khai không có %s: %v", k, pub)
		}
	}
}

func TestNewsErrorMapping(t *testing.T) {
	cases := []struct {
		err  error
		code int
		want string
	}{
		{store.ErrSelfPublish, 403, "PUBLISH_SELF_APPROVAL_FORBIDDEN"},
		{store.ErrNotDraft, 422, "CASE_INVALID_TRANSITION"},
		{store.ErrNotFound, 404, "NOT_FOUND"},
		{store.ErrStaleVersion, 409, "CONFLICT_STALE_VERSION"},
		{&store.OpenDraftError{DraftID: draftID}, 409, "CONFLICT_DUPLICATE"},
		{store.ErrNewsCategoryFrozen, 422, "CASE_INVALID_TRANSITION"},
	}
	for _, c := range cases {
		ts := newsServer(t, &fakeNews{err: c.err})
		code, m := doBody(t, ts, "POST", "/api/v1/admin/news/drafts/"+articleID+"/publish", "leader", `{"publish_note":" Đã kiểm "}`, nil)
		if code != c.code || errCode(m) != c.want {
			t.Errorf("%v: %d %v", c.err, code, m)
		}
		if errors.Is(c.err, store.ErrSelfPublish) && !isSelfApproval(m) {
			t.Errorf("tin tức: 403 phải kèm details drafted_by/same_as_drafter: %v", m)
		}
	}
	ts := newsServer(t, &fakeNews{err: store.ErrNotPublished})
	if code, m := doBody(t, ts, "POST", "/api/v1/admin/news/"+articleID+"/withdraw", "leader", `{"reason":"Thay thế"}`, nil); code != 422 {
		t.Fatalf("thu hồi tin chưa phát hành: %d %v", code, m)
	}
}

func TestNewsPublishAndWithdrawBody(t *testing.T) {
	fn := &fakeNews{}
	ts := newsServer(t, fn)
	pub := "/api/v1/admin/news/drafts/" + articleID + "/publish"
	if code, m := doBody(t, ts, "POST", pub, "leader", `{"effective_from":"2027-01-01T00:00:00+07:00"}`, nil); code != 400 || !hasField(m, "effective_from") {
		t.Fatalf("effective_from chưa hỗ trợ (CC-134): %d %v", code, m)
	}
	if code, m := doBody(t, ts, "POST", pub, "leader", `{"effective_from":null,"publish_note":"  Đã rà soát  "}`, nil); code != 200 || fn.gotNote != "Đã rà soát" || fn.gotBy.ID != other {
		t.Fatalf("phát hành: %d %v %q", code, m, fn.gotNote)
	}
	wd := "/api/v1/admin/news/" + articleID + "/withdraw"
	for _, b := range []string{`{}`, `{"reason":"   "}`} {
		if code, m := doBody(t, ts, "POST", wd, "leader", b, nil); code != 400 || !hasField(m, "reason") {
			t.Fatalf("thu hồi thiếu lý do %s: %d %v", b, code, m)
		}
	}
	// NewsWithdrawRequest.reason_code: có giá trị thì 400 tới khi chốt CC-224; null được nhận.
	if code, m := doBody(t, ts, "POST", wd, "leader", `{"reason":"x","reason_code":"replaced"}`, nil); code != 400 || !hasField(m, "reason_code") {
		t.Fatalf("reason_code có giá trị: %d %v", code, m)
	}
	code, m := doBody(t, ts, "POST", wd, "leader", `{"reason":"Văn bản đã được thay thế","reason_code":null}`, nil)
	if code != 200 || fn.gotNote != "Văn bản đã được thay thế" {
		t.Fatalf("thu hồi: %d", code)
	}
	// Phản hồi phát hành, thu hồi là NewsItem quản trị (QT-NW9).
	if d := m["data"].(map[string]any); d["article_status"] == nil || d["id"] != articleID || d["published_version_no"] != float64(1) {
		t.Fatalf("NewsItem: %v", d)
	}
}

func TestPublicNewsList(t *testing.T) {
	fn := &fakeNews{}
	ts := newsServer(t, fn)
	resp, err := http.Get(ts.URL + "/api/v1/news?category=guide,policy&q=hướng%20dẫn&sort=published_at")
	if err != nil {
		t.Fatal(err)
	}
	_ = resp.Body.Close()
	if resp.StatusCode != 200 || resp.Header.Get("Cache-Control") != publicCacheControl {
		t.Fatalf("danh sách công khai: %d %q", resp.StatusCode, resp.Header.Get("Cache-Control"))
	}
	if len(fn.gotFilter.Categories) != 2 || fn.gotFilter.Query != "hướng dẫn" || !fn.gotFilter.Ascending {
		t.Fatalf("bộ lọc: %+v", fn.gotFilter)
	}
	code, m := do(t, ts, "GET", "/api/v1/news", "")
	data := m["data"].([]any)[0].(map[string]any)
	meta := m["meta"].(map[string]any)
	if _, ok := data["attachment_keys"]; ok {
		t.Fatal("attachment_keys chỉ ở /admin/news** (QT-NW9)")
	}
	if code != 200 || data["body"] != nil || data["drafted_by"] != nil || data["status"] != "published" ||
		meta["category_counts"].(map[string]any)["guide"] != float64(1) {
		t.Fatalf("NewsItem công khai: %v %v", data, meta)
	}
	for _, q := range []string{"category=auction", "q=a", "sort=title", "page=0"} {
		if code, _ := do(t, ts, "GET", "/api/v1/news?"+q, ""); code != 400 {
			t.Errorf("%s phải 400: %d", q, code)
		}
	}
}

func TestPublicNewsDetailWithdrawn(t *testing.T) {
	e := sampleEntry()
	e.Article.Status = "withdrawn"
	wAt := time.Date(2026, 12, 10, 3, 0, 0, 0, time.UTC)
	reason, by := "Văn bản đã được thay thế", other
	w := e.Version
	w.WithdrawnAt, w.WithdrawReason, w.WithdrawnBy = &wAt, &reason, &by
	fn := &fakeNews{public: store.PublicNews{Entry: e, Withdrawal: &w,
		History: []store.NewsHistoryItem{{VersionNo: 1, PublishedAt: *e.Version.PublishedAt, WithdrawnAt: &wAt}}}}
	ts := newsServer(t, fn)
	code, m := do(t, ts, "GET", "/api/v1/news/tin-gia-lap?version_no=1", "")
	data := m["data"].(map[string]any)
	if code != 200 || fn.gotVersion != 1 || data["status"] != "withdrawn" || data["withdraw_reason"] != reason ||
		data["withdrawn_by"].(map[string]any)["id"] != other || len(data["version_history"].([]any)) != 1 ||
		data["body"] != "Toàn văn giả lập" || data["effective_from"] != nil {
		t.Fatalf("chi tiết tin đã thu hồi: %d %v", code, data)
	}
	if code, _ := do(t, ts, "GET", "/api/v1/news/Sai_Slug", ""); code != 404 {
		t.Fatalf("slug sai dạng: %d", code)
	}
	if code, _ := do(t, ts, "GET", "/api/v1/news/tin-gia-lap?version_no=0", ""); code != 400 {
		t.Fatalf("version_no = 0: %d", code)
	}
}
