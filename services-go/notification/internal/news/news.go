// Package news giữ quy tắc thuần của tin tức và thông báo chính thức (docs/04 mục 3.24,
// db/notification V001 mục 10.18–10.20): giá trị enum, kiểm nội dung bản nháp, đường dẫn công khai.
//
// Soạn và phát hành tách endpoint, tách mã quyền (news.draft, news.publish; QT-NW1, PM-3); người
// phát hành không được là người đã soạn hoặc sửa bản nháp đó (QT-NW2, AC-006) — store kiểm.
package news

import (
	"errors"
	"regexp"
	"slices"
	"strings"
	"unicode"
	"unicode/utf8"
)

// Categories là enum news_category (db/notification V001), đúng thứ tự khai báo.
// CẦN CHỐT: CC-117 — thẻ "Thông tin đấu giá" trên News.dc.html chưa có giá trị enum.
var Categories = []string{"policy", "guide", "announcement", "price_notice"}

// Trạng thái: enum publishable_content_status (db/common V001).
const (
	StatusDraft     = "draft"
	StatusPublished = "published"
	StatusWithdrawn = "withdrawn"
)

// Hành động của content_publication_log (enum content_publication_action).
const (
	ActionDraftCreated = "draft_created"
	ActionDraftUpdated = "draft_updated"
	ActionPublished    = "published"
	ActionWithdrawn    = "withdrawn"
)

// ContentKind là giá trị content_kind của tin tức.
const ContentKind = "news_article"

// Giới hạn độ dài là đề xuất của task T4.4 (lược đồ không đặt giới hạn), đủ cho tiêu đề và tóm
// tắt hiển thị trên thẻ tin; toàn văn bị chặn bởi giới hạn thân yêu cầu của httpapi.
const (
	MaxSlugLen      = 200
	MaxTitleRunes   = 300
	MaxSummaryRunes = 1000
	MaxReasonRunes  = 1000
	// MaxAttachmentKeys, MaxAttachmentKeyLen giới hạn attachment_keys của một phiên bản (đề xuất kỹ
	// thuật của task T4.11 để chặn thân yêu cầu bất thường; lược đồ không đặt giới hạn).
	MaxAttachmentKeys   = 50
	MaxAttachmentKeyLen = 512
)

// SlugPattern: chữ thường không dấu, số, nối bằng gạch ngang.
var SlugPattern = regexp.MustCompile(`^[a-z0-9]+(?:-[a-z0-9]+)*$`)

// ValidSlug cho biết s là đường dẫn công khai hợp lệ.
func ValidSlug(s string) bool { return len(s) <= MaxSlugLen && SlugPattern.MatchString(s) }

// ValidCategory cho biết c thuộc enum news_category.
func ValidCategory(c string) bool { return slices.Contains(Categories, c) }

// FieldError là lỗi dữ liệu của một trường (httpapi trả 400 VALIDATION_FAILED kèm details).
type FieldError struct {
	Field string
	Issue string
}

func (e *FieldError) Error() string { return e.Field + ": " + e.Issue }

// IsFieldError cho biết err là FieldError.
func IsFieldError(err error) bool {
	var fe *FieldError
	return errors.As(err, &fe)
}

// Content là nội dung một phiên bản tin.
type Content struct {
	Title   string
	Summary string
	Body    string
}

// checkText kiểm một trường văn bản: không rỗng sau khi bỏ khoảng trắng, không có ký tự NUL
// (PostgreSQL không nhận), không quá maxRunes (0 là không giới hạn).
func checkText(field, v string, maxRunes int) error {
	switch {
	case strings.TrimSpace(v) == "":
		return &FieldError{Field: field, Issue: "bắt buộc, không được rỗng"}
	case strings.ContainsRune(v, 0):
		return &FieldError{Field: field, Issue: "chứa ký tự không hợp lệ"}
	case maxRunes > 0 && utf8.RuneCountInString(v) > maxRunes:
		return &FieldError{Field: field, Issue: "quá độ dài cho phép"}
	}
	return nil
}

// Validate kiểm nội dung trước khi lưu hoặc phát hành.
//
// CẦN CHỐT: CC-134 — định dạng toàn văn (văn bản thuần, Markdown hay HTML đã lọc). Tới khi chốt,
// body lưu nguyên văn bản thuần và client hiển thị như văn bản, không chèn HTML (docs/09 "Quản lý
// biểu mẫu và quản lý tin tức"); service không tự lọc thẻ để không đoán danh sách thẻ được phép.
func (c Content) Validate() error {
	if err := checkText("title", c.Title, MaxTitleRunes); err != nil {
		return err
	}
	if err := checkText("summary", c.Summary, MaxSummaryRunes); err != nil {
		return err
	}
	return checkText("body", c.Body, 0)
}

// ValidateAttachmentKeys kiểm khoá tệp đính kèm (news_article_version.attachment_keys, NewsDraftWrite):
// mỗi khoá không rỗng, không khoảng trắng hai đầu, không ký tự điều khiển, không trùng nhau.
func ValidateAttachmentKeys(keys []string) error {
	if len(keys) > MaxAttachmentKeys {
		return &FieldError{Field: "attachment_keys", Issue: "quá số tệp đính kèm cho phép"}
	}
	seen := make(map[string]bool, len(keys))
	for _, k := range keys {
		switch {
		case k == "" || strings.TrimSpace(k) != k:
			return &FieldError{Field: "attachment_keys", Issue: "khoá tệp không được rỗng hay có khoảng trắng hai đầu"}
		case len(k) > MaxAttachmentKeyLen || strings.IndexFunc(k, unicode.IsControl) >= 0:
			return &FieldError{Field: "attachment_keys", Issue: "khoá tệp quá dài hoặc chứa ký tự không hợp lệ"}
		case seen[k]:
			return &FieldError{Field: "attachment_keys", Issue: "khoá tệp trùng nhau"}
		}
		seen[k] = true
	}
	return nil
}

// ValidateReason kiểm lý do thu hồi (chk_nav_withdrawn: không rỗng; NewsWithdrawRequest.reason, QT-NW11).
//
// CẦN CHỐT: CC-224 — A-21 đòi chọn lý do thu hồi từ danh mục; danh mục chưa có. Tới khi chốt nhận
// chuỗi tự do bắt buộc, reason_code luôn vắng (httpapi trả 400 nếu có giá trị).
func ValidateReason(reason string) error {
	return checkText("reason", reason, MaxReasonRunes)
}

// vietnameseFold đổi chữ có dấu tiếng Việt (đã viết thường) sang chữ không dấu.
var vietnameseFold = func() map[rune]rune {
	m := map[rune]rune{'đ': 'd'}
	for base, group := range map[rune]string{
		'a': "àáảãạăằắẳẵặâầấẩẫậ", 'e': "èéẻẽẹêềếểễệ", 'i': "ìíỉĩị",
		'o': "òóỏõọôồốổỗộơờớởỡợ", 'u': "ùúủũụưừứửữự", 'y': "ỳýỷỹỵ",
	} {
		for _, r := range group {
			m[r] = base
		}
	}
	return m
}()

// SlugFromTitle dựng đường dẫn công khai từ tiêu đề: bỏ dấu, chữ thường, ký tự khác chữ số thành
// gạch ngang, cắt ở MaxSlugLen. Tiêu đề không còn ký tự nào dùng được trả "".
func SlugFromTitle(title string) string {
	var b strings.Builder
	dash := false
	for _, r := range strings.ToLower(title) {
		if f, ok := vietnameseFold[r]; ok {
			r = f
		}
		if (r >= 'a' && r <= 'z') || (r >= '0' && r <= '9') {
			if dash && b.Len() > 0 {
				b.WriteByte('-')
			}
			dash = false
			b.WriteRune(r)
			continue
		}
		dash = true
	}
	s := b.String()
	if len(s) > MaxSlugLen {
		s = strings.TrimRight(s[:MaxSlugLen], "-")
	}
	return s
}
