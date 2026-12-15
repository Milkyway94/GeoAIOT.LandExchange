package httpapi

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"strconv"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/news"
	"gddd-cantho/services-go/notification/internal/outbox"
	"gddd-cantho/services-go/notification/internal/store"
)

// News là phần store dùng cho /admin/news/** và /news/** (docs/04 mục 3.24).
type News interface {
	ListNewsAdmin(ctx context.Context, limit, offset int) ([]store.NewsEntry, int, error)
	CreateNewsDraft(ctx context.Context, by outbox.Officer, in store.NewsDraftInput, at time.Time) (store.NewsEntry, error)
	UpdateNewsDraft(ctx context.Context, articleID string, ifMatch int, by outbox.Officer, in store.NewsDraftInput, at time.Time) (store.NewsEntry, error)
	PublishNews(ctx context.Context, articleID string, by outbox.Officer, note string, at time.Time) (store.NewsEntry, error)
	WithdrawNews(ctx context.Context, articleID string, by outbox.Officer, reason string, at time.Time) (store.NewsEntry, error)
	ListPublishedNews(ctx context.Context, f store.PublicNewsFilter, limit, offset int) ([]store.NewsEntry, int, map[string]int, error)
	PublishedNews(ctx context.Context, slug string, versionNo int) (store.PublicNews, error)
}

// maxNewsBody giới hạn thân yêu cầu soạn tin (toàn văn dài hơn mẫu thông báo). Đề xuất của
// task T4.4.
const maxNewsBody = 256 << 10

// publicCacheControl: GET /news cache CDN 300 giây (QT-NW6).
const publicCacheControl = "public, max-age=300"

// Giới hạn tham số q của GET /news (OpenAPI: minLength 2, maxLength 200).
const (
	minQueryRunes = 2
	maxQueryRunes = 200
)

// registerNews: soạn, sửa, xem danh sách quản trị dùng news.draft; phát hành, thu hồi dùng
// news.publish (QT-NW1, PM-3). Không có tham số phát hành trên endpoint soạn. Chặn người soạn tự
// phát hành ở store (QT-NW2), không theo vai trò. Hai tuyến công khai không cần đăng nhập.
func (h *Handler) registerNews(mux *http.ServeMux) {
	mux.HandleFunc("GET /api/v1/admin/news", h.officer(identity.PermNewsDraft, h.listNewsAdmin))
	mux.HandleFunc("POST /api/v1/admin/news/drafts", h.officer(identity.PermNewsDraft, h.createNewsDraft))
	mux.HandleFunc("PATCH /api/v1/admin/news/drafts/{id}", h.officer(identity.PermNewsDraft, h.updateNewsDraft))
	mux.HandleFunc("POST /api/v1/admin/news/drafts/{id}/publish", h.officer(identity.PermNewsPublish, h.publishNews))
	mux.HandleFunc("POST /api/v1/admin/news/{id}/withdraw", h.officer(identity.PermNewsPublish, h.withdrawNews))
	mux.HandleFunc("GET /api/v1/news", h.listPublicNews)
	mux.HandleFunc("GET /api/v1/news/{slug}", h.getPublicNews)
}

// newsError ánh xạ lỗi store sang mã lỗi docs/04.
func (h *Handler) newsError(w http.ResponseWriter, r *http.Request, err error) {
	var od *store.OpenDraftError
	var fe *news.FieldError
	switch {
	case errors.Is(err, store.ErrNotFound):
		err = apperr.New(apperr.NotFound)
	case errors.As(err, &od):
		err = apperr.New(apperr.ConflictDuplicate, apperr.WithDetails(apperr.FieldDetail{Field: "draft_id",
			Issue: "Tin đã có bản nháp đang mở", Value: od.DraftID}))
	case errors.Is(err, store.ErrStaleVersion):
		err = apperr.New(apperr.ConflictStaleVersion)
	case errors.Is(err, store.ErrSelfPublish):
		err = selfPublishError()
	case errors.Is(err, store.ErrNotDraft):
		err = apperr.New(apperr.CaseInvalidTransition, apperr.WithReason("tin không có bản nháp đang mở"))
	case errors.Is(err, store.ErrNotPublished):
		err = apperr.New(apperr.CaseInvalidTransition, apperr.WithReason("tin không ở trạng thái đã phát hành"))
	case errors.Is(err, store.ErrNewsCategoryFrozen):
		err = apperr.New(apperr.CaseInvalidTransition, apperr.WithReason(err.Error()))
	case errors.As(err, &fe):
		err = fieldError(fe.Field, fe.Issue)
	}
	h.fail(w, r, err)
}

// newsJSON dựng NewsItem. public = true: không trả drafted_by (vùng công khai chỉ cần người phát
// hành và người thu hồi, AC-007; đề xuất của T4.4) và không trả toàn văn ở danh sách.
// effective_from, issuing_unit_name, pdf_url trả null (CẦN CHỐT: CC-134, QT-NW8).
func newsJSON(e store.NewsEntry, r refs, public, withBody bool) map[string]any {
	v := e.Version
	out := map[string]any{
		"id": e.Article.ID, "slug": e.Article.Slug, "title": v.Title, "summary": v.Summary, "body": nil,
		"category": e.Article.Category, "status": v.Status, "drafted_by": r.ref(&v.DraftedBy),
		"published_by": r.ref(v.PublishedBy), "published_at": v.PublishedAt, "withdrawn_at": v.WithdrawnAt,
		"withdraw_reason": v.WithdrawReason, "withdrawn_by": r.ref(v.WithdrawnBy), "version_no": v.VersionNo,
		"effective_from": nil, "issuing_unit_name": nil, "pdf_url": nil, "version_history": nil, "version": v.Version,
	}
	if withBody {
		out["body"] = v.Body
	}
	if public {
		out["drafted_by"] = nil
		out["status"] = e.Article.Status
		return out
	}
	// Quản trị: status là của phiên bản đang trả (bản mới nhất, có thể là bản nháp); hai trường
	// thêm cho biết trạng thái của tin và phiên bản đang hiển thị công khai (đề xuất của T4.4).
	// is_pinned, attachment_keys chỉ ở /admin/news** (docs/04 QT-NW9, task T4.C0).
	out["article_status"] = e.Article.Status
	out["published_version_no"] = e.Article.PublishedVersionNo
	// is_pinned: news_article.is_pinned, giá trị đang hiển thị công khai (của tin). version_is_pinned:
	// news_article_version.is_pinned của phiên bản trả về; với bản nháp là giá trị sẽ có hiệu lực khi phát hành
	// (QT-NW9, QT-NW13, task T4.C3; CSDL buộc bằng notification V007).
	out["is_pinned"] = e.Article.IsPinned
	out["version_is_pinned"] = v.IsPinned
	keys := v.AttachmentKeys
	if keys == nil {
		keys = []string{}
	}
	out["attachment_keys"] = keys
	return out
}

func entryIDs(e store.NewsEntry) []*string {
	return []*string{&e.Version.DraftedBy, e.Version.PublishedBy, e.Version.WithdrawnBy}
}

func (h *Handler) writeNews(w http.ResponseWriter, r *http.Request, code int, e store.NewsEntry) {
	w.Header().Set("ETag", strconv.Quote(strconv.Itoa(e.Version.Version)))
	writeJSON(w, code, map[string]any{"data": newsJSON(e, h.officerRefs(r.Context(), entryIDs(e)...), false, true)})
}

func (h *Handler) listNewsAdmin(w http.ResponseWriter, r *http.Request, _ caller) {
	page, size, ok := paging(r)
	if !ok {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithReason("page ≥ 1, page_size 1–100")))
		return
	}
	es, total, err := h.News.ListNewsAdmin(r.Context(), size, (page-1)*size)
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	var ids []*string
	for _, e := range es {
		ids = append(ids, entryIDs(e)...)
	}
	names := h.officerRefs(r.Context(), ids...)
	data := make([]map[string]any, 0, len(es))
	for _, e := range es {
		data = append(data, newsJSON(e, names, false, true))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": pageMeta(page, size, total)})
}

// newsDraftBody là NewsDraftWrite (contracts/openapi notification-service, docs/04 QT-NW9, task T4.C0):
// thân của cả POST /admin/news/drafts và PATCH /admin/news/drafts/{id}. category, title, summary, body
// bắt buộc ở cả hai; article_id chỉ ở POST. Không có trường status, published_* hay cờ phát hành
// (QT-NW1). Trường lạ trả 400 (additionalProperties: false).
type newsDraftBody struct {
	ArticleID      *string   `json:"article_id"`
	Slug           *string   `json:"slug"`
	Category       *string   `json:"category"`
	Title          *string   `json:"title"`
	Summary        *string   `json:"summary"`
	Body           *string   `json:"body"`
	IsPinned       *bool     `json:"is_pinned"`
	AttachmentKeys *[]string `json:"attachment_keys"`
}

// input kiểm dạng từng trường theo NewsDraftWrite.
func (b newsDraftBody) input() (store.NewsDraftInput, error) {
	in := store.NewsDraftInput{ArticleID: b.ArticleID, Slug: b.Slug, Category: b.Category,
		Title: b.Title, Summary: b.Summary, Body: b.Body, IsPinned: b.IsPinned, AttachmentKeys: []string{}}
	for _, f := range []struct {
		name string
		v    *string
	}{{"category", b.Category}, {"title", b.Title}, {"summary", b.Summary}, {"body", b.Body}} {
		if f.v == nil {
			return in, fieldError(f.name, "bắt buộc")
		}
	}
	switch {
	case b.ArticleID != nil && uuid.Validate(*b.ArticleID) != nil:
		return in, fieldError("article_id", "phải là uuid của tin đã có")
	case b.Slug != nil && !news.ValidSlug(*b.Slug):
		return in, fieldError("slug", "chữ thường không dấu, số, nối bằng gạch ngang")
	case !news.ValidCategory(*b.Category):
		return in, fieldError("category", "một giá trị của news_category")
	}
	if b.AttachmentKeys != nil {
		if err := news.ValidateAttachmentKeys(*b.AttachmentKeys); err != nil {
			return in, err
		}
		in.AttachmentKeys = append([]string{}, *b.AttachmentKeys...)
	}
	return in, nil
}

func (h *Handler) createNewsDraft(w http.ResponseWriter, r *http.Request, c caller) {
	var body newsDraftBody
	if err := decodeLimited(r, &body, false, maxNewsBody); err != nil {
		h.fail(w, r, err)
		return
	}
	in, err := body.input()
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	e, err := h.News.CreateNewsDraft(r.Context(), c.by(), in, h.now())
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	h.writeNews(w, r, http.StatusCreated, e)
}

// articlePath đọc {id} là news_article.id (NewsItem.id). Mỗi tin có tối đa một bản nháp mở
// (uq_nav_open_draft), nên drafts/{id} chỉ đúng một bản nháp.
func articlePath(r *http.Request) (string, bool) {
	id := r.PathValue("id")
	return id, uuid.Validate(id) == nil
}

func (h *Handler) updateNewsDraft(w http.ResponseWriter, r *http.Request, c caller) {
	id, ok := articlePath(r)
	if !ok {
		h.newsError(w, r, store.ErrNotFound)
		return
	}
	ifMatch, ok := parseIfMatch(r.Header.Get("If-Match"))
	if !ok {
		h.fail(w, r, fieldError("If-Match", "bắt buộc, là version của bản nháp"))
		return
	}
	var body newsDraftBody
	if err := decodeLimited(r, &body, false, maxNewsBody); err != nil {
		h.fail(w, r, err)
		return
	}
	if body.ArticleID != nil {
		h.fail(w, r, fieldError("article_id", "không dùng khi sửa bản nháp"))
		return
	}
	in, err := body.input()
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	e, err := h.News.UpdateNewsDraft(r.Context(), id, ifMatch, c.by(), in, h.now())
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	h.writeNews(w, r, http.StatusOK, e)
}

func (h *Handler) publishNews(w http.ResponseWriter, r *http.Request, c caller) {
	id, ok := articlePath(r)
	if !ok {
		h.newsError(w, r, store.ErrNotFound)
		return
	}
	var body struct {
		EffectiveFrom *time.Time `json:"effective_from"`
		PublishNote   *string    `json:"publish_note"`
	}
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	// CẦN CHỐT: CC-134 — news_article_version chưa có cột ngày hiệu lực; phát hành hẹn giờ cũng
	// chưa có. Nhận effective_from rồi phát hành ngay sẽ sai ý người phát hành, nên từ chối.
	if body.EffectiveFrom != nil {
		h.fail(w, r, fieldError("effective_from", "tin tức chưa hỗ trợ ngày hiệu lực (CC-134), gửi null"))
		return
	}
	note := ""
	if body.PublishNote != nil {
		note = strings.TrimSpace(*body.PublishNote)
	}
	if utf8.RuneCountInString(note) > news.MaxReasonRunes || strings.ContainsRune(note, 0) {
		h.fail(w, r, fieldError("publish_note", "quá độ dài cho phép hoặc chứa ký tự không hợp lệ"))
		return
	}
	e, err := h.News.PublishNews(r.Context(), id, c.by(), note, h.now())
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	h.writeNews(w, r, http.StatusOK, e)
}

func (h *Handler) withdrawNews(w http.ResponseWriter, r *http.Request, c caller) {
	id, ok := articlePath(r)
	if !ok {
		h.newsError(w, r, store.ErrNotFound)
		return
	}
	// NewsWithdrawRequest (docs/04 QT-NW11, task T4.C0).
	var body struct {
		Reason     *string `json:"reason"`
		ReasonCode *string `json:"reason_code"`
	}
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	// CẦN CHỐT: CC-224 — danh mục lý do thu hồi chưa có; reason_code có giá trị thì 400 tới khi chốt.
	if body.ReasonCode != nil {
		h.fail(w, r, fieldError("reason_code", "chưa có danh mục lý do thu hồi (CC-224), để trống và ghi lý do ở reason"))
		return
	}
	reason := ""
	if body.Reason != nil {
		reason = strings.TrimSpace(*body.Reason)
	}
	if err := news.ValidateReason(reason); err != nil {
		h.newsError(w, r, err)
		return
	}
	e, err := h.News.WithdrawNews(r.Context(), id, c.by(), reason, h.now())
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	h.writeNews(w, r, http.StatusOK, e)
}

func writePublicJSON(w http.ResponseWriter, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", publicCacheControl)
	w.WriteHeader(http.StatusOK)
	_ = json.NewEncoder(w).Encode(v)
}

// publicFilter đọc category (một hoặc nhiều giá trị, cách nhau dấu phẩy), q, sort.
func publicFilter(r *http.Request) (store.PublicNewsFilter, error) {
	var f store.PublicNewsFilter
	query := r.URL.Query()
	for _, raw := range query["category"] {
		for _, c := range strings.Split(raw, ",") {
			if !news.ValidCategory(c) {
				return f, fieldError("category", "giá trị của news_category: policy, guide, announcement, price_notice")
			}
			f.Categories = append(f.Categories, c)
		}
	}
	if query.Has("q") {
		f.Query = strings.TrimSpace(query.Get("q"))
		if n := utf8.RuneCountInString(f.Query); n < minQueryRunes || n > maxQueryRunes || strings.ContainsRune(f.Query, 0) {
			return f, fieldError("q", "từ 2 đến 200 ký tự")
		}
	}
	switch query.Get("sort") {
	case "", "-published_at":
	case "published_at":
		f.Ascending = true
	default:
		return f, apperr.New(apperr.ValidationSortNotAllowed, apperr.WithDetails(apperr.FieldDetail{Field: "sort",
			Issue: "-published_at hoặc published_at"}))
	}
	return f, nil
}

// listPublicNews: không cần đăng nhập (QT-NW6). Phản hồi chỉ là nội dung tin, không chứa mã hồ
// sơ, tên công dân, số định danh.
func (h *Handler) listPublicNews(w http.ResponseWriter, r *http.Request) {
	r = withRequestID(r)
	page, size, ok := paging(r)
	if !ok {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithReason("page ≥ 1, page_size 1–100")))
		return
	}
	f, err := publicFilter(r)
	if err != nil {
		h.fail(w, r, err)
		return
	}
	es, total, counts, err := h.News.ListPublishedNews(r.Context(), f, size, (page-1)*size)
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	var ids []*string
	for _, e := range es {
		ids = append(ids, e.Version.PublishedBy)
	}
	names := h.officerRefs(r.Context(), ids...)
	data := make([]map[string]any, 0, len(es))
	for _, e := range es {
		data = append(data, newsJSON(e, names, true, false))
	}
	meta := pageMeta(page, size, total)
	meta["category_counts"] = counts
	writePublicJSON(w, map[string]any{"data": data, "meta": meta})
}

// getPublicNews: phiên bản đang phát hành hoặc version_no đã từng phát hành, kèm version_history.
// Tin đã thu hồi vẫn mở được kèm withdrawn_at, withdraw_reason, withdrawn_by (AC-007).
func (h *Handler) getPublicNews(w http.ResponseWriter, r *http.Request) {
	r = withRequestID(r)
	slug := r.PathValue("slug")
	if !news.ValidSlug(slug) {
		h.newsError(w, r, store.ErrNotFound)
		return
	}
	versionNo, ok := intParam(r, "version_no", 0, 1, 1_000_000)
	if !ok {
		h.fail(w, r, fieldError("version_no", "số nguyên ≥ 1"))
		return
	}
	p, err := h.News.PublishedNews(r.Context(), slug, versionNo)
	if err != nil {
		h.newsError(w, r, err)
		return
	}
	e := p.Entry
	if p.Withdrawal != nil {
		e.Version.WithdrawnAt, e.Version.WithdrawReason, e.Version.WithdrawnBy =
			p.Withdrawal.WithdrawnAt, p.Withdrawal.WithdrawReason, p.Withdrawal.WithdrawnBy
	} else {
		e.Version.WithdrawnAt, e.Version.WithdrawReason, e.Version.WithdrawnBy = nil, nil, nil
	}
	out := newsJSON(e, h.officerRefs(r.Context(), e.Version.PublishedBy, e.Version.WithdrawnBy), true, true)
	history := p.History
	if history == nil {
		history = []store.NewsHistoryItem{}
	}
	out["version_history"] = history
	writePublicJSON(w, map[string]any{"data": out})
}
