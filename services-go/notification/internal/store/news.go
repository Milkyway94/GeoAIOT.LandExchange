package store

import (
	"context"
	"errors"
	"fmt"
	"slices"
	"strings"
	"time"

	"github.com/google/uuid"
	"github.com/jackc/pgx/v5"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/apperr/pgerr"
	"gddd-cantho/services-go/notification/internal/news"
	"gddd-cantho/services-go/notification/internal/outbox"
)

// ErrNewsCategoryFrozen: đổi loại tin của tin đã từng phát hành (loại tin là thuộc tính của tin
// trên trang công khai, đổi ở bản nháp sẽ đổi ngay danh sách công khai trước khi phát hành).
var ErrNewsCategoryFrozen = errors.New("tin đã phát hành không đổi được loại tin")

// ErrNewsPinFrozen: đổi is_pinned của tin đã từng phát hành qua bản nháp. is_pinned là cột của
// news_article (không theo phiên bản) và quyết định thứ tự trên trang công khai, nên đổi ở bản nháp sẽ
// đổi trang công khai ngay mà không qua người phát hành (AC-006).
// CẦN CHỐT: T4.11-NEWS-PIN — ghim hoặc bỏ ghim tin đã phát hành đi qua bước nào (cột theo phiên bản
// hay thao tác riêng có quyền news.publish); tới khi chốt chỉ đổi được khi tin chưa từng phát hành.
var ErrNewsPinFrozen = errors.New("tin đã phát hành không đổi được trạng thái ghim qua bản nháp")

// NewsAuditCategory là audit_action_category của dòng kiểm toán phát hành, thu hồi tin (docs/04
// QT-NW12, task T4.C0, đề xuất của tài liệu): config_change, không thêm giá trị enum.
const NewsAuditCategory = "config_change"

// NewsArticle là một dòng news_article.
type NewsArticle struct {
	ID                 string
	Slug               string
	Category           string
	Status             string
	CurrentVersionNo   *int
	PublishedVersionNo *int
	PublishedAt        *time.Time
	WithdrawnAt        *time.Time
	IsPinned           bool
	Version            int
}

// NewsVersion là một dòng news_article_version.
type NewsVersion struct {
	ID             string
	ArticleID      string
	VersionNo      int
	Title          string
	Summary        string
	Body           string
	Status         string
	DraftedBy      string
	DraftedAt      time.Time
	PublishedBy    *string
	PublishedAt    *time.Time
	WithdrawnBy    *string
	WithdrawnAt    *time.Time
	WithdrawReason *string
	AttachmentKeys []string
	Version        int
}

// NewsEntry là một tin cùng phiên bản đang trả.
type NewsEntry struct {
	Article NewsArticle
	Version NewsVersion
}

// NewsHistoryItem là một phiên bản đã phát hành (version_history).
type NewsHistoryItem struct {
	VersionNo   int        `json:"version_no"`
	PublishedAt time.Time  `json:"published_at"`
	WithdrawnAt *time.Time `json:"withdrawn_at"`
}

// PublicNews là chi tiết công khai một tin.
type PublicNews struct {
	Entry   NewsEntry
	History []NewsHistoryItem
	// Withdrawal là phiên bản bị thu hồi (người, lúc, lý do) khi tin đang ở trạng thái withdrawn.
	Withdrawal *NewsVersion
}

// NewsDraftInput là nội dung soạn. Trường nil thì giữ nguyên (sửa) hoặc lấy từ phiên bản mới nhất
// (bản nháp phiên bản mới của tin đã có).
type NewsDraftInput struct {
	// ArticleID khác nil: tạo bản nháp phiên bản mới cho tin đã có (QT-NW4).
	ArticleID *string
	Slug      *string
	Category  *string
	Title     *string
	Summary   *string
	Body      *string
	// IsPinned nil thì giữ giá trị cũ (tin mới: false).
	IsPinned *bool
	// AttachmentKeys là khoá tệp đính kèm của phiên bản; nil hay rỗng là không có tệp (NewsDraftWrite:
	// vắng thì rỗng).
	AttachmentKeys []string
}

// PublicNewsFilter là bộ lọc của GET /news.
type PublicNewsFilter struct {
	Categories []string
	Query      string
	Ascending  bool
}

const newsArticleCols = `a.id::text, a.slug, a.category::text, a.status::text, a.current_version_no, a.published_version_no,
	a.published_at, a.withdrawn_at, a.is_pinned, a.version`

const newsVersionCols = `v.id::text, v.article_id::text, v.version_no, v.title, v.summary, v.body, v.status::text,
	v.drafted_by_officer_id::text, v.drafted_at, v.published_by_officer_id::text, v.published_at,
	v.withdrawn_by_officer_id::text, v.withdrawn_at, v.withdraw_reason, v.attachment_keys, v.version`

func newsArticleDest(a *NewsArticle) []any {
	return []any{&a.ID, &a.Slug, &a.Category, &a.Status, &a.CurrentVersionNo, &a.PublishedVersionNo,
		&a.PublishedAt, &a.WithdrawnAt, &a.IsPinned, &a.Version}
}

func newsVersionDest(v *NewsVersion) []any {
	return []any{&v.ID, &v.ArticleID, &v.VersionNo, &v.Title, &v.Summary, &v.Body, &v.Status, &v.DraftedBy, &v.DraftedAt,
		&v.PublishedBy, &v.PublishedAt, &v.WithdrawnBy, &v.WithdrawnAt, &v.WithdrawReason, &v.AttachmentKeys, &v.Version}
}

func scanNewsEntry(row pgx.Row) (NewsEntry, error) {
	var e NewsEntry
	err := row.Scan(append(newsArticleDest(&e.Article), newsVersionDest(&e.Version)...)...)
	return e, err
}

func scanNewsArticle(row pgx.Row) (NewsArticle, error) {
	var a NewsArticle
	err := row.Scan(newsArticleDest(&a)...)
	if errors.Is(err, pgx.ErrNoRows) {
		return a, ErrNotFound
	}
	return a, err
}

func scanNewsVersion(row pgx.Row) (NewsVersion, error) {
	var v NewsVersion
	err := row.Scan(newsVersionDest(&v)...)
	if errors.Is(err, pgx.ErrNoRows) {
		return v, ErrNotFound
	}
	return v, err
}

func wrapNewsErr(what string, err error) error {
	if err == nil {
		return nil
	}
	var od *OpenDraftError
	switch {
	case errors.Is(err, ErrNotFound), errors.Is(err, ErrNotDraft), errors.Is(err, ErrNotPublished),
		errors.Is(err, ErrSelfPublish), errors.Is(err, ErrStaleVersion), errors.Is(err, ErrNewsCategoryFrozen),
		errors.Is(err, ErrNewsPinFrozen),
		errors.As(err, &od), news.IsFieldError(err):
		return err
	}
	if _, ok := apperr.As(err); ok {
		return err
	}
	if e, ok := pgerr.Translate(err); ok {
		return e
	}
	return fmt.Errorf("%s: %w", what, err)
}

// lockArticle khoá một tin theo id.
func lockArticle(ctx context.Context, tx pgx.Tx, id string) (NewsArticle, error) {
	return scanNewsArticle(tx.QueryRow(ctx, `SELECT `+newsArticleCols+` FROM notification.news_article a
		WHERE a.id = $1::uuid FOR UPDATE`, id))
}

// lockNewsVersion khoá một phiên bản theo điều kiện trên bí danh v.
func lockNewsVersion(ctx context.Context, tx pgx.Tx, where string, args ...any) (NewsVersion, error) {
	return scanNewsVersion(tx.QueryRow(ctx, `SELECT `+newsVersionCols+` FROM notification.news_article_version v
		WHERE `+where+` FOR UPDATE`, args...))
}

func openDraft(ctx context.Context, tx pgx.Tx, articleID string) (NewsVersion, error) {
	v, err := lockNewsVersion(ctx, tx, `v.article_id = $1::uuid AND v.status = 'draft'`, articleID)
	if errors.Is(err, ErrNotFound) {
		return v, ErrNotDraft
	}
	return v, err
}

// logPublication ghi một dòng content_publication_log (bảng bất biến).
func logPublication(ctx context.Context, tx pgx.Tx, slug string, versionNo int, action string, draftedBy, publishedBy *string,
	actedBy string, at time.Time, reason, auditID *string) error {
	_, err := tx.Exec(ctx, `INSERT INTO notification.content_publication_log
		(content_kind, content_ref, content_version_no, action, drafted_by_officer_id, published_by_officer_id,
		 acted_by_officer_id, acted_at, reason, audit_log_id)
		VALUES ($1, $2, $3, $4, $5::uuid, $6::uuid, $7::uuid, $8, $9, $10::uuid)`,
		news.ContentKind, slug, versionNo, action, draftedBy, publishedBy, actedBy, at, reason, auditID)
	if err != nil {
		return fmt.Errorf("ghi nhật ký phát hành: %w", err)
	}
	return nil
}

func mergeContent(base NewsVersion, in NewsDraftInput) news.Content {
	return news.Content{Title: strOr(in.Title, base.Title), Summary: strOr(in.Summary, base.Summary), Body: strOr(in.Body, base.Body)}
}

// slugTaken trả lỗi 409 cho đường dẫn đã có.
func slugTaken(slug string, cause error) error {
	return apperr.New(apperr.ConflictDuplicate, apperr.WithCause(cause),
		apperr.WithDetails(apperr.FieldDetail{Field: "slug", Issue: "Đường dẫn đã được dùng cho tin khác", Value: slug}))
}

// pickSlug chọn đường dẫn cho tin mới: theo yêu cầu (trùng thì 409), hoặc dựng từ tiêu đề và
// thêm hậu tố ngẫu nhiên khi trùng.
func pickSlug(ctx context.Context, tx pgx.Tx, requested *string, title string) (string, error) {
	slug := ""
	if requested != nil {
		slug = *requested
	} else if slug = news.SlugFromTitle(title); slug == "" {
		return "", &news.FieldError{Field: "slug", Issue: "tiêu đề không dựng được đường dẫn, cần gửi slug"}
	}
	var taken bool
	if err := tx.QueryRow(ctx, `SELECT EXISTS (SELECT 1 FROM notification.news_article WHERE slug = $1)`, slug).Scan(&taken); err != nil {
		return "", fmt.Errorf("kiểm đường dẫn: %w", err)
	}
	if !taken {
		return slug, nil
	}
	if requested != nil {
		return "", slugTaken(slug, nil)
	}
	suffix := strings.ReplaceAll(uuid.NewString(), "-", "")[:8]
	if len(slug)+1+len(suffix) > news.MaxSlugLen {
		slug = strings.TrimRight(slug[:news.MaxSlugLen-1-len(suffix)], "-")
	}
	return slug + "-" + suffix, nil
}

// CreateNewsDraft tạo bản nháp: tin mới (phiên bản 1) hoặc phiên bản mới của tin đã có (QT-NW4,
// tối đa một bản nháp mở mỗi tin). Ghi content_publication_log action draft_created.
func (s *Store) CreateNewsDraft(ctx context.Context, by outbox.Officer, in NewsDraftInput, at time.Time) (NewsEntry, error) {
	var out NewsEntry
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		var err error
		if in.ArticleID == nil {
			out, err = s.createArticle(ctx, tx, by, in, at)
		} else {
			out, err = s.createNextVersion(ctx, tx, by, in, at)
		}
		if err != nil {
			return err
		}
		return logPublication(ctx, tx, out.Article.Slug, out.Version.VersionNo, news.ActionDraftCreated, &by.ID, nil, by.ID, at, nil, nil)
	})
	// Hai yêu cầu đồng thời: uq_nav_open_draft (phiên bản mới) hoặc UNIQUE slug (tin mới) chặn.
	if isDuplicate(err) {
		if in.ArticleID != nil {
			return NewsEntry{}, s.openDraftConflict(ctx, *in.ArticleID, err)
		}
		return NewsEntry{}, slugTaken(strOr(in.Slug, ""), err)
	}
	return out, wrapNewsErr("tạo bản nháp tin", err)
}

// openDraftConflict dựng OpenDraftError khi uq_nav_open_draft chặn hai yêu cầu đồng thời.
func (s *Store) openDraftConflict(ctx context.Context, articleID string, cause error) error {
	var id string
	if err := s.pool.QueryRow(ctx, `SELECT id::text FROM notification.news_article_version
		WHERE article_id = $1::uuid AND status = 'draft'`, articleID).Scan(&id); err != nil {
		return wrapNewsErr("tạo bản nháp tin", cause)
	}
	return &OpenDraftError{DraftID: id}
}

func (s *Store) createArticle(ctx context.Context, tx pgx.Tx, by outbox.Officer, in NewsDraftInput, at time.Time) (NewsEntry, error) {
	if in.Category == nil || !news.ValidCategory(*in.Category) {
		return NewsEntry{}, &news.FieldError{Field: "category", Issue: "bắt buộc, một giá trị của news_category"}
	}
	c := mergeContent(NewsVersion{}, in)
	if err := c.Validate(); err != nil {
		return NewsEntry{}, err
	}
	slug, err := pickSlug(ctx, tx, in.Slug, c.Title)
	if err != nil {
		return NewsEntry{}, err
	}
	var articleID string
	pinned := in.IsPinned != nil && *in.IsPinned
	if err := tx.QueryRow(ctx, `INSERT INTO notification.news_article (slug, category, current_version_no, is_pinned)
		VALUES ($1, $2::notification.news_category, 1, $3) RETURNING id::text`, slug, *in.Category, pinned).Scan(&articleID); err != nil {
		return NewsEntry{}, err
	}
	return insertNewsVersion(ctx, tx, articleID, 1, c, attachmentKeys(in), by.ID, at)
}

// attachmentKeys trả khoá tệp của bản nháp, không bao giờ nil (cột NOT NULL DEFAULT '{}').
func attachmentKeys(in NewsDraftInput) []string {
	if in.AttachmentKeys == nil {
		return []string{}
	}
	return in.AttachmentKeys
}

// pinChange kiểm đổi is_pinned qua bản nháp: chỉ khi tin chưa từng phát hành (ErrNewsPinFrozen).
// changed = true khi cần ghi giá trị mới vào news_article.
func pinChange(a NewsArticle, in NewsDraftInput) (changed bool, err error) {
	if in.IsPinned == nil || *in.IsPinned == a.IsPinned {
		return false, nil
	}
	if a.PublishedVersionNo != nil || a.Status != news.StatusDraft {
		return false, ErrNewsPinFrozen
	}
	return true, nil
}

func insertNewsVersion(ctx context.Context, tx pgx.Tx, articleID string, no int, c news.Content, keys []string, drafter string,
	at time.Time) (NewsEntry, error) {
	if _, err := tx.Exec(ctx, `INSERT INTO notification.news_article_version
		(article_id, version_no, title, summary, body, attachment_keys, drafted_by_officer_id, drafted_at)
		VALUES ($1::uuid, $2, $3, $4, $5, $6, $7::uuid, $8)`, articleID, no, c.Title, c.Summary, c.Body, keys, drafter, at); err != nil {
		return NewsEntry{}, err
	}
	return entryByVersion(ctx, tx, articleID, no)
}

func entryByVersion(ctx context.Context, tx pgx.Tx, articleID string, no int) (NewsEntry, error) {
	e, err := scanNewsEntry(tx.QueryRow(ctx, `SELECT `+newsArticleCols+`, `+newsVersionCols+`
		FROM notification.news_article a JOIN notification.news_article_version v ON v.article_id = a.id
		WHERE a.id = $1::uuid AND v.version_no = $2`, articleID, no))
	if errors.Is(err, pgx.ErrNoRows) {
		return e, ErrNotFound
	}
	return e, err
}

func (s *Store) createNextVersion(ctx context.Context, tx pgx.Tx, by outbox.Officer, in NewsDraftInput, at time.Time) (NewsEntry, error) {
	a, err := lockArticle(ctx, tx, *in.ArticleID)
	if err != nil {
		return NewsEntry{}, err
	}
	if in.Slug != nil && *in.Slug != a.Slug {
		return NewsEntry{}, &news.FieldError{Field: "slug", Issue: "đường dẫn công khai của tin không đổi được"}
	}
	if in.Category != nil && *in.Category != a.Category {
		return NewsEntry{}, ErrNewsCategoryFrozen
	}
	if _, err := pinChange(a, in); err != nil {
		return NewsEntry{}, err
	}
	var draftID string
	err = tx.QueryRow(ctx, `SELECT id::text FROM notification.news_article_version
		WHERE article_id = $1::uuid AND status = 'draft'`, a.ID).Scan(&draftID)
	if err == nil {
		return NewsEntry{}, &OpenDraftError{DraftID: draftID}
	}
	if !errors.Is(err, pgx.ErrNoRows) {
		return NewsEntry{}, fmt.Errorf("đọc bản nháp mở: %w", err)
	}
	cur := 0
	if a.CurrentVersionNo != nil {
		cur = *a.CurrentVersionNo
	}
	base, err := lockNewsVersion(ctx, tx, `v.article_id = $1::uuid AND v.version_no = $2`, a.ID, cur)
	if err != nil {
		return NewsEntry{}, fmt.Errorf("đọc phiên bản mới nhất: %w", err)
	}
	c := mergeContent(base, in)
	if err := c.Validate(); err != nil {
		return NewsEntry{}, err
	}
	if _, err := tx.Exec(ctx, `UPDATE notification.news_article SET current_version_no = $2, version = version + 1
		WHERE id = $1::uuid`, a.ID, cur+1); err != nil {
		return NewsEntry{}, fmt.Errorf("cập nhật tin: %w", err)
	}
	return insertNewsVersion(ctx, tx, a.ID, cur+1, c, attachmentKeys(in), by.ID, at)
}

// UpdateNewsDraft sửa bản nháp đang mở của tin articleID với khoá lạc quan theo version của bản
// nháp (If-Match). Người sửa ghi content_publication_log draft_updated: người đã sửa cũng không
// được phát hành bản nháp đó (QT-NW2). Loại tin đổi được khi tin chưa từng phát hành.
func (s *Store) UpdateNewsDraft(ctx context.Context, articleID string, ifMatch int, by outbox.Officer, in NewsDraftInput, at time.Time) (NewsEntry, error) {
	var out NewsEntry
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		a, err := lockArticle(ctx, tx, articleID)
		if err != nil {
			return err
		}
		d, err := openDraft(ctx, tx, a.ID)
		if err != nil {
			return err
		}
		if d.Version != ifMatch {
			return ErrStaleVersion
		}
		if in.Slug != nil && *in.Slug != a.Slug {
			return &news.FieldError{Field: "slug", Issue: "đường dẫn công khai của tin không đổi được"}
		}
		if in.Category != nil && *in.Category != a.Category {
			if a.PublishedVersionNo != nil || a.Status != news.StatusDraft {
				return ErrNewsCategoryFrozen
			}
			if _, err := tx.Exec(ctx, `UPDATE notification.news_article SET category = $2::notification.news_category,
				version = version + 1 WHERE id = $1::uuid`, a.ID, *in.Category); err != nil {
				return fmt.Errorf("đổi loại tin: %w", err)
			}
		}
		pin, err := pinChange(a, in)
		if err != nil {
			return err
		}
		if pin {
			if _, err := tx.Exec(ctx, `UPDATE notification.news_article SET is_pinned = $2, version = version + 1
				WHERE id = $1::uuid`, a.ID, *in.IsPinned); err != nil {
				return fmt.Errorf("đổi trạng thái ghim: %w", err)
			}
		}
		c := mergeContent(d, in)
		if err := c.Validate(); err != nil {
			return err
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.news_article_version SET title = $2, summary = $3, body = $4,
			attachment_keys = $5, version = version + 1 WHERE id = $1::uuid AND status = 'draft'`,
			d.ID, c.Title, c.Summary, c.Body, attachmentKeys(in)); err != nil {
			return fmt.Errorf("sửa bản nháp tin: %w", err)
		}
		if err := logPublication(ctx, tx, a.Slug, d.VersionNo, news.ActionDraftUpdated, &d.DraftedBy, nil, by.ID, at, nil, nil); err != nil {
			return err
		}
		out, err = entryByVersion(ctx, tx, a.ID, d.VersionNo)
		return err
	})
	return out, wrapNewsErr("sửa bản nháp tin", err)
}

// draftEditors trả mọi cán bộ đã soạn hoặc sửa bản nháp (người soạn cộng người có dòng
// draft_created, draft_updated của phiên bản này).
func draftEditors(ctx context.Context, tx pgx.Tx, slug string, d NewsVersion) ([]string, error) {
	rows, err := tx.Query(ctx, `SELECT DISTINCT acted_by_officer_id::text FROM notification.content_publication_log
		WHERE content_kind = 'news_article' AND content_ref = $1 AND content_version_no = $2
		  AND action IN ('draft_created', 'draft_updated')`, slug, d.VersionNo)
	if err != nil {
		return nil, fmt.Errorf("đọc người sửa bản nháp: %w", err)
	}
	ids, err := pgx.CollectRows(rows, pgx.RowTo[string])
	if err != nil {
		return nil, fmt.Errorf("đọc người sửa bản nháp: %w", err)
	}
	if !slices.Contains(ids, d.DraftedBy) {
		ids = append(ids, d.DraftedBy)
	}
	slices.Sort(ids)
	return ids, nil
}

// PublishNews phát hành bản nháp đang mở của tin (QT-NW1..NW5): người phát hành không là người
// soạn hay người đã sửa bản nháp, kể cả khi có cả hai quyền; ghi content_publication_log và
// audit.entry_recorded (cả người soạn và người phát hành) trong cùng giao dịch.
func (s *Store) PublishNews(ctx context.Context, articleID string, by outbox.Officer, note string, at time.Time) (NewsEntry, error) {
	var out NewsEntry
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		a, err := lockArticle(ctx, tx, articleID)
		if err != nil {
			return err
		}
		d, err := openDraft(ctx, tx, a.ID)
		if err != nil {
			return err
		}
		editors, err := draftEditors(ctx, tx, a.Slug, d)
		if err != nil {
			return err
		}
		if slices.Contains(editors, by.ID) {
			return ErrSelfPublish
		}
		if err := (news.Content{Title: d.Title, Summary: d.Summary, Body: d.Body}).Validate(); err != nil {
			return err
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.news_article_version SET status = 'published',
			published_by_officer_id = $2::uuid, published_at = $3, version = version + 1 WHERE id = $1::uuid`, d.ID, by.ID, at); err != nil {
			return fmt.Errorf("phát hành phiên bản: %w", err)
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.news_article SET status = 'published', published_version_no = $2,
			published_at = $3, withdrawn_at = NULL, version = version + 1 WHERE id = $1::uuid`, a.ID, d.VersionNo, at); err != nil {
			return fmt.Errorf("cập nhật tin: %w", err)
		}
		details := map[string]any{"article_id": a.ID, "slug": a.Slug, "category": a.Category, "version_no": d.VersionNo,
			"drafted_by_officer_id": d.DraftedBy, "editor_officer_ids": editors, "published_by_officer_id": by.ID}
		var reason *string
		if note != "" {
			details["publish_note"] = note
			reason = &note
		}
		auditID, err := s.newsAudit(ctx, tx, by, "news.publish", "Phát hành tin", a.Slug, d, details, at)
		if err != nil {
			return err
		}
		if err := logPublication(ctx, tx, a.Slug, d.VersionNo, news.ActionPublished, &d.DraftedBy, &by.ID, by.ID, at, reason, &auditID); err != nil {
			return err
		}
		out, err = entryByVersion(ctx, tx, a.ID, d.VersionNo)
		return err
	})
	return out, wrapNewsErr("phát hành tin", err)
}

// WithdrawNews thu hồi tin đang phát hành (QT-NW7: không xoá, giữ nội dung và lịch sử). Ghi
// content_publication_log và audit.entry_recorded kèm người soạn, người phát hành, người thu hồi.
func (s *Store) WithdrawNews(ctx context.Context, articleID string, by outbox.Officer, reason string, at time.Time) (NewsEntry, error) {
	var out NewsEntry
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		a, err := lockArticle(ctx, tx, articleID)
		if err != nil {
			return err
		}
		if a.Status != news.StatusPublished || a.PublishedVersionNo == nil {
			return ErrNotPublished
		}
		v, err := lockNewsVersion(ctx, tx, `v.article_id = $1::uuid AND v.version_no = $2`, a.ID, *a.PublishedVersionNo)
		if err != nil {
			return err
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.news_article_version SET status = 'withdrawn',
			withdrawn_by_officer_id = $2::uuid, withdrawn_at = $3, withdraw_reason = $4, version = version + 1
			WHERE id = $1::uuid`, v.ID, by.ID, at, reason); err != nil {
			return fmt.Errorf("thu hồi phiên bản: %w", err)
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.news_article SET status = 'withdrawn', withdrawn_at = $2,
			version = version + 1 WHERE id = $1::uuid`, a.ID, at); err != nil {
			return fmt.Errorf("cập nhật tin: %w", err)
		}
		details := map[string]any{"article_id": a.ID, "slug": a.Slug, "category": a.Category, "version_no": v.VersionNo,
			"drafted_by_officer_id": v.DraftedBy, "published_by_officer_id": v.PublishedBy,
			"withdrawn_by_officer_id": by.ID, "withdraw_reason": reason}
		auditID, err := s.newsAudit(ctx, tx, by, "news.withdraw", "Thu hồi tin", a.Slug, v, details, at)
		if err != nil {
			return err
		}
		if err := logPublication(ctx, tx, a.Slug, v.VersionNo, news.ActionWithdrawn, &v.DraftedBy, v.PublishedBy, by.ID, at, &reason, &auditID); err != nil {
			return err
		}
		out, err = entryByVersion(ctx, tx, a.ID, v.VersionNo)
		return err
	})
	return out, wrapNewsErr("thu hồi tin", err)
}

// newsAudit ghi audit.entry_recorded vào hộp thư ra, trả audit_log.id (envelope.aggregate_id,
// blockchain-service dùng làm khoá audit_log) để ghi content_publication_log.audit_log_id.
// Bản ghi kiểm toán đi vào lô Merkle ghi mốc của blockchain-service như mọi bản ghi khác; không có
// nhánh nào bỏ qua.
//
// Nhóm kiểm toán là config_change theo docs/04 QT-NW12 (task T4.C0, đề xuất của tài liệu; thay
// CẦN CHỐT T4.4-NEWS-AUDIT-CATEGORY), mã thao tác news.publish, news.withdraw.
func (s *Store) newsAudit(ctx context.Context, tx pgx.Tx, by outbox.Officer, action, label, slug string, v NewsVersion,
	details map[string]any, at time.Time) (string, error) {
	ev, err := outbox.NewOfficerAudit(ctx, by, outbox.Audit{Category: NewsAuditCategory, ActionCode: action, ActionLabel: label,
		TargetType: "news_article_version", TargetID: v.ID, TargetLabel: fmt.Sprintf("%s@v%d", slug, v.VersionNo),
		Details: details}, at)
	if err != nil {
		return "", err
	}
	if err := insertOutbox(ctx, tx, ev); err != nil {
		return "", err
	}
	return ev.AggregateID, nil
}

// ListNewsAdmin trả mọi tin (kể cả bản nháp, tin đã thu hồi) cùng phiên bản mới nhất, sửa gần
// nhất trước.
func (s *Store) ListNewsAdmin(ctx context.Context, limit, offset int) ([]NewsEntry, int, error) {
	var total int
	if err := s.pool.QueryRow(ctx, `SELECT count(*) FROM notification.news_article`).Scan(&total); err != nil {
		return nil, 0, fmt.Errorf("đếm tin: %w", err)
	}
	rows, err := s.pool.Query(ctx, `SELECT `+newsArticleCols+`, `+newsVersionCols+`
		FROM notification.news_article a
		JOIN notification.news_article_version v ON v.article_id = a.id AND v.version_no = a.current_version_no
		ORDER BY a.updated_at DESC, a.id LIMIT $1 OFFSET $2`, limit, offset)
	if err != nil {
		return nil, 0, fmt.Errorf("đọc tin: %w", err)
	}
	out, err := pgx.CollectRows(rows, func(r pgx.CollectableRow) (NewsEntry, error) { return scanNewsEntry(r) })
	if err != nil {
		return nil, 0, fmt.Errorf("đọc tin: %w", err)
	}
	return out, total, nil
}

// likePattern dựng mẫu ILIKE chứa q, thoát ký tự đại diện.
func likePattern(q string) string {
	if q == "" {
		return ""
	}
	r := strings.NewReplacer(`\`, `\\`, `%`, `\%`, `_`, `\_`)
	return "%" + r.Replace(q) + "%"
}

// publishedWhere là điều kiện chung của danh sách công khai: tin đang phát hành, khớp q
// ($1, rỗng là không lọc) trên tiêu đề, tóm tắt của phiên bản đang phát hành.
const publishedWhere = `a.status = 'published'
	AND ($1 = '' OR v.title ILIKE $1 ESCAPE '\' OR v.summary ILIKE $1 ESCAPE '\')`

const publishedFrom = `notification.news_article a
	JOIN notification.news_article_version v ON v.article_id = a.id AND v.version_no = a.published_version_no`

// ListPublishedNews trả tin đang phát hành (tin ghim trước), tổng số và số tin theo loại (theo q,
// bỏ qua lọc loại tin).
func (s *Store) ListPublishedNews(ctx context.Context, f PublicNewsFilter, limit, offset int) ([]NewsEntry, int, map[string]int, error) {
	q := likePattern(f.Query)
	cats := f.Categories
	if cats == nil {
		cats = []string{}
	}
	counts := map[string]int{}
	for _, c := range news.Categories {
		counts[c] = 0
	}
	rows, err := s.pool.Query(ctx, `SELECT a.category::text, count(*) FROM `+publishedFrom+` WHERE `+publishedWhere+`
		GROUP BY a.category`, q)
	if err != nil {
		return nil, 0, nil, fmt.Errorf("đếm tin theo loại: %w", err)
	}
	for rows.Next() {
		var c string
		var n int
		if err := rows.Scan(&c, &n); err != nil {
			rows.Close()
			return nil, 0, nil, fmt.Errorf("đếm tin theo loại: %w", err)
		}
		counts[c] = n
	}
	rows.Close()
	if err := rows.Err(); err != nil {
		return nil, 0, nil, fmt.Errorf("đếm tin theo loại: %w", err)
	}
	where := publishedWhere + ` AND (cardinality($2::text[]) = 0 OR a.category::text = ANY($2::text[]))`
	var total int
	if err := s.pool.QueryRow(ctx, `SELECT count(*) FROM `+publishedFrom+` WHERE `+where, q, cats).Scan(&total); err != nil {
		return nil, 0, nil, fmt.Errorf("đếm tin: %w", err)
	}
	order := "DESC"
	if f.Ascending {
		order = "ASC"
	}
	rows, err = s.pool.Query(ctx, `SELECT `+newsArticleCols+`, `+newsVersionCols+` FROM `+publishedFrom+` WHERE `+where+`
		ORDER BY a.is_pinned DESC, a.published_at `+order+`, a.id LIMIT $3 OFFSET $4`, q, cats, limit, offset)
	if err != nil {
		return nil, 0, nil, fmt.Errorf("đọc tin: %w", err)
	}
	out, err := pgx.CollectRows(rows, func(r pgx.CollectableRow) (NewsEntry, error) { return scanNewsEntry(r) })
	if err != nil {
		return nil, 0, nil, fmt.Errorf("đọc tin: %w", err)
	}
	return out, total, counts, nil
}

// PublishedNews trả chi tiết công khai theo đường dẫn: phiên bản đang phát hành (versionNo = 0)
// hoặc một phiên bản đã từng phát hành. Tin chưa từng phát hành, bản nháp trả ErrNotFound; tin đã
// thu hồi vẫn mở được (AC-007).
func (s *Store) PublishedNews(ctx context.Context, slug string, versionNo int) (PublicNews, error) {
	var out PublicNews
	err := pgx.BeginTxFunc(ctx, s.pool, pgx.TxOptions{AccessMode: pgx.ReadOnly, IsoLevel: pgx.RepeatableRead}, func(tx pgx.Tx) error {
		a, err := scanNewsArticle(tx.QueryRow(ctx, `SELECT `+newsArticleCols+` FROM notification.news_article a
			WHERE a.slug = $1 AND a.status IN ('published', 'withdrawn')`, slug))
		if err != nil {
			return err
		}
		if a.PublishedVersionNo == nil {
			return ErrNotFound
		}
		n := *a.PublishedVersionNo
		if versionNo > 0 {
			n = versionNo
		}
		v, err := scanNewsVersion(tx.QueryRow(ctx, `SELECT `+newsVersionCols+` FROM notification.news_article_version v
			WHERE v.article_id = $1::uuid AND v.version_no = $2 AND v.published_at IS NOT NULL`, a.ID, n))
		if err != nil {
			return err
		}
		out.Entry = NewsEntry{Article: a, Version: v}
		if a.Status == news.StatusWithdrawn {
			w, err := scanNewsVersion(tx.QueryRow(ctx, `SELECT `+newsVersionCols+` FROM notification.news_article_version v
				WHERE v.article_id = $1::uuid AND v.version_no = $2`, a.ID, *a.PublishedVersionNo))
			if err != nil {
				return fmt.Errorf("đọc phiên bản đã thu hồi: %w", err)
			}
			out.Withdrawal = &w
		}
		rows, err := tx.Query(ctx, `SELECT version_no, published_at, withdrawn_at FROM notification.news_article_version
			WHERE article_id = $1::uuid AND published_at IS NOT NULL ORDER BY version_no DESC`, a.ID)
		if err != nil {
			return fmt.Errorf("đọc lịch sử phiên bản: %w", err)
		}
		out.History, err = pgx.CollectRows(rows, pgx.RowToStructByPos[NewsHistoryItem])
		return err
	})
	if err != nil {
		return PublicNews{}, wrapNewsErr("đọc tin", err)
	}
	return out, nil
}
