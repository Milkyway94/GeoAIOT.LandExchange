// Package template là phần thuần của mẫu thông báo theo phiên bản: kiểm nội dung bản nháp, chọn
// phiên bản dùng để gửi, dựng nội dung cho một kênh. Mẫu lưu ở notification.notification_template
// và notification_template_version (db/notification V003, task T2.C2; CC-152); gói store đọc ghi.
//
// Quy tắc (docs/04 mục 3.19 QT-TP1..TP8, AC-006, AC-007; luật riêng: "không gửi dữ liệu cá nhân
// ngoài mẫu đã duyệt"):
//   - Phiên bản rời trạng thái nháp thì không sửa nội dung (trigger trg_ntv_content_frozen chặn ở
//     CSDL; store không có câu lệnh nào sửa nội dung phiên bản khác draft).
//   - Chỉ gửi bằng phiên bản published đã tới effective_from; withdrawn không gửi được nữa.
//   - Biến thay thế phải khớp đúng danh sách placeholders của phiên bản: thiếu hay thừa đều lỗi.
//     Giá trị biến không được chứa số định danh, số điện thoại, thư điện tử.
//   - Kênh gửi phải thuộc notification_template.channels.
package template

import (
	"encoding/json"
	"errors"
	"fmt"
	"regexp"
	"slices"
	"sort"
	"strconv"
	"strings"
	"time"
	"unicode/utf8"

	"gddd-cantho/services-go/notification/internal/pii"
)

// Trạng thái phiên bản và đầu mục: enum publishable_content_status (db/common V001).
const (
	StatusDraft     = "draft"
	StatusPublished = "published"
	StatusWithdrawn = "withdrawn"
)

// Topics là giá trị hợp lệ của topic (chk_nt_topic, chk_notif_topic; account_security thêm ở
// db/notification V004, task T2.C3; privacy_request, periodic_report thêm ở V005, task T4.C2).
var Topics = []string{"case_state", "supplement", "financial", "area_news", "account_security", "privacy_request",
	"periodic_report"}

// TopicAccountSecurity là chủ đề thông báo an ninh tài khoản (phiên bị người khác thu hồi, QT-SS8).
// Không thuộc notification_topics mà công dân bật tắt: không tắt được (db/notification V004).
const TopicAccountSecurity = "account_security"

// Chủ đề nhắc hạn gửi cán bộ (db/notification V005): hạn 72 giờ của yêu cầu chủ thể dữ liệu, kỳ báo cáo định kỳ quá
// hạn. Nghĩa vụ thời hạn của cán bộ, không tắt được.
const (
	TopicPrivacyRequest = "privacy_request"
	TopicPeriodicReport = "periodic_report"
)

// IsMandatoryTopic cho biết chủ đề luôn gửi, không phụ thuộc lựa chọn chủ đề của người nhận.
func IsMandatoryTopic(topic string) bool {
	return topic == TopicAccountSecurity || topic == TopicPrivacyRequest || topic == TopicPeriodicReport
}

// Channels là enum notification_channel (db/common V001).
var Channels = []string{"zalo", "sms", "email", "in_app"}

// MaxValueRunes là độ dài tối đa một giá trị biến (maxLength 500 của notification.dispatch.v1).
const MaxValueRunes = 500

// Version là một phiên bản mẫu kèm thông tin đầu mục cần để gửi.
type Version struct {
	ID        string
	Code      string
	VersionNo int
	Status    string
	// Topic, Channels lấy từ notification_template.
	Topic    string
	Channels []string
	// EffectiveFrom: zero khi chưa phát hành.
	EffectiveFrom time.Time
	Placeholders  []string
	// Title là tiêu đề trong ứng dụng và tiêu đề thư điện tử.
	Title string
	// Body là nội dung đầy đủ: trong ứng dụng, thư điện tử.
	Body string
	// ShortBody là nội dung ngắn cho SMS và Zalo; rỗng = NULL.
	ShortBody string
}

// Rendered là nội dung đã dựng cho một kênh.
type Rendered struct {
	Code      string
	VersionNo int
	Topic     string
	Title     string
	Body      string
}

// Lỗi phân loại. Mọi lỗi của gói này là lỗi dữ liệu: thử lại vô ích.
var (
	ErrUnknownTemplate    = errors.New("mẫu thông báo không có")
	ErrVersionNotUsable   = errors.New("phiên bản mẫu không dùng được (bản nháp, đã thu hồi hoặc chưa hiệu lực)")
	ErrVariables          = errors.New("biến thay thế không khớp mẫu")
	ErrPersonalDataValue  = errors.New("giá trị biến chứa dữ liệu cá nhân ngoài mẫu đã duyệt")
	ErrUnknownChannel     = errors.New("kênh không thuộc enum notification_channel")
	ErrChannelNotAllowed  = errors.New("kênh không thuộc notification_template.channels")
	ErrInvalidDraftFields = errors.New("nội dung bản nháp không hợp lệ")
)

// IsDataError cho biết err là lỗi dữ liệu của gói này (thử lại vô ích).
func IsDataError(err error) bool {
	for _, e := range []error{ErrUnknownTemplate, ErrVersionNotUsable, ErrVariables, ErrPersonalDataValue,
		ErrUnknownChannel, ErrChannelNotAllowed, ErrInvalidDraftFields} {
		if errors.Is(err, e) {
			return true
		}
	}
	return false
}

var (
	placeholderPattern = regexp.MustCompile(`\{\{([a-z][a-z0-9_]*)\}\}`)
	placeholderName    = regexp.MustCompile(`^[a-z][a-z0-9_]{0,62}$`)
	// CodePattern là chk_nt_code.
	CodePattern = regexp.MustCompile(`^[a-z][a-z0-9_]*$`)
)

// Key là "<code>@v<số phiên bản>".
func (v Version) Key() string { return fmt.Sprintf("%s@v%d", v.Code, v.VersionNo) }

// NeedsShortBody cho biết mẫu có kênh sms hoặc zalo (cần short_body).
func NeedsShortBody(channels []string) bool {
	return slices.Contains(channels, "sms") || slices.Contains(channels, "zalo")
}

// ValidateContent kiểm nội dung một phiên bản (bản nháp trước khi lưu, phiên bản trước khi phát
// hành) theo kênh của đầu mục. Trả lỗi bọc ErrInvalidDraftFields kèm danh sách vấn đề.
func ValidateContent(v Version, channels []string) error {
	var problems []string
	if strings.TrimSpace(v.Title) == "" || strings.TrimSpace(v.Body) == "" {
		problems = append(problems, "thiếu title hoặc body")
	}
	if NeedsShortBody(channels) && strings.TrimSpace(v.ShortBody) == "" {
		problems = append(problems, "mẫu có kênh sms hoặc zalo phải có short_body")
	}
	if v.ShortBody != "" && strings.TrimSpace(v.ShortBody) == "" {
		problems = append(problems, "short_body chỉ có dấu trắng")
	}
	used := map[string]bool{}
	for _, s := range []string{v.Title, v.Body, v.ShortBody} {
		for _, m := range placeholderPattern.FindAllStringSubmatch(s, -1) {
			used[m[1]] = true
		}
		if strings.Count(s, "{{") != len(placeholderPattern.FindAllString(s, -1)) {
			problems = append(problems, "cú pháp biến sai: chỉ dùng {{ten_bien}} chữ thường")
		}
	}
	seen := map[string]bool{}
	for _, name := range v.Placeholders {
		if !placeholderName.MatchString(name) {
			problems = append(problems, "tên biến sai dạng: "+name)
		}
		if seen[name] {
			problems = append(problems, "biến khai báo hai lần: "+name)
		}
		seen[name] = true
		if !used[name] {
			problems = append(problems, "biến khai báo mà không dùng: "+name)
		}
	}
	for name := range used {
		if !seen[name] {
			problems = append(problems, "biến chưa khai báo: "+name)
		}
	}
	if len(problems) > 0 {
		sort.Strings(problems)
		problems = slices.Compact(problems)
		return fmt.Errorf("%w: %s", ErrInvalidDraftFields, strings.Join(problems, "; "))
	}
	return nil
}

// Pick chọn phiên bản để gửi trong các phiên bản của một mẫu: pinned > 0 thì đúng phiên bản đó
// (phải published và đã hiệu lực); pinned = 0 thì phiên bản published số lớn nhất đã hiệu lực.
func Pick(code string, versions []Version, pinned int, at time.Time) (Version, error) {
	if len(versions) == 0 {
		return Version{}, fmt.Errorf("%w: %s", ErrUnknownTemplate, code)
	}
	usable := func(v Version) bool {
		return v.Status == StatusPublished && !v.EffectiveFrom.IsZero() && !v.EffectiveFrom.After(at)
	}
	if pinned > 0 {
		for _, v := range versions {
			if v.VersionNo == pinned {
				if !usable(v) {
					return Version{}, fmt.Errorf("%w: %s", ErrVersionNotUsable, v.Key())
				}
				return v, nil
			}
		}
		return Version{}, fmt.Errorf("%w: %s@v%d", ErrUnknownTemplate, code, pinned)
	}
	var best *Version
	for i := range versions {
		if usable(versions[i]) && (best == nil || versions[i].VersionNo > best.VersionNo) {
			best = &versions[i]
		}
	}
	if best == nil {
		return Version{}, fmt.Errorf("%w: %s không có phiên bản đang phát hành", ErrVersionNotUsable, code)
	}
	return *best, nil
}

// Render dựng nội dung cho kênh. vars phải khớp đúng Placeholders trừ biến của bản triển khai; biến của bản triển
// khai lấy từ d (DeploymentPlaceholders).
func (v Version) Render(channel string, vars map[string]string, d Deployment) (Rendered, error) {
	if !slices.Contains(Channels, channel) {
		return Rendered{}, fmt.Errorf("%w: %s", ErrUnknownChannel, channel)
	}
	if !slices.Contains(v.Channels, channel) {
		return Rendered{}, fmt.Errorf("%w: %s không gửi qua %s", ErrChannelNotAllowed, v.Code, channel)
	}
	if err := v.CheckVars(vars); err != nil {
		return Rendered{}, err
	}
	body := v.Body
	if channel == "sms" || channel == "zalo" {
		if strings.TrimSpace(v.ShortBody) == "" {
			return Rendered{}, fmt.Errorf("%w: %s thiếu short_body cho %s", ErrVersionNotUsable, v.Key(), channel)
		}
		body = v.ShortBody
	}
	all := v.withDeployment(vars, d)
	return Rendered{Code: v.Code, VersionNo: v.VersionNo, Topic: v.Topic, Title: fill(v.Title, all), Body: fill(body, all)}, nil
}

// ExtractPlaceholders tách tên biến {{ten_bien}} theo thứ tự xuất hiện đầu tiên trong các đoạn
// văn bản (title, body, short_body): placeholders của bản nháp do service tách, không nhận từ
// người soạn (TemplateDraftWrite, task T2.C3).
func ExtractPlaceholders(texts ...string) []string {
	out := []string{}
	for _, s := range texts {
		for _, m := range placeholderPattern.FindAllStringSubmatch(s, -1) {
			if !slices.Contains(out, m[1]) {
				out = append(out, m[1])
			}
		}
	}
	return out
}

// SampleValues đổi sample_data (giá trị JSON tuỳ ý theo lược đồ) thành giá trị biến: chuỗi giữ
// nguyên, số, đúng sai đổi sang dạng chữ; null, mảng, đối tượng là lỗi. Giá trị chứa dữ liệu cá
// nhân, cú pháp mẫu hay dài quá MaxValueRunes là lỗi; chuỗi rỗng coi như chưa có giá trị.
func SampleValues(sample map[string]any) (map[string]string, error) {
	out := make(map[string]string, len(sample))
	keys := make([]string, 0, len(sample))
	for k := range sample {
		keys = append(keys, k)
	}
	sort.Strings(keys)
	for _, k := range keys {
		var val string
		switch x := sample[k].(type) {
		case string:
			val = x
		case bool:
			val = strconv.FormatBool(x)
		case json.Number:
			val = x.String()
		case float64:
			val = strconv.FormatFloat(x, 'f', -1, 64)
		default:
			return nil, fmt.Errorf("%w: sample_data.%s phải là chuỗi, số hoặc đúng sai", ErrInvalidDraftFields, k)
		}
		if utf8.RuneCountInString(val) > MaxValueRunes || strings.Contains(val, "{{") {
			return nil, fmt.Errorf("%w: sample_data.%s quá %d ký tự hoặc chứa cú pháp mẫu", ErrInvalidDraftFields, k, MaxValueRunes)
		}
		if pii.Contains(val) {
			return nil, fmt.Errorf("%w: sample_data.%s chứa dữ liệu cá nhân", ErrInvalidDraftFields, k)
		}
		if strings.TrimSpace(val) != "" {
			out[k] = val
		}
	}
	return out, nil
}

// PreviewChannel dựng tiêu đề và nội dung cho kênh như khi gửi (sms, zalo dùng short_body nếu có),
// không kiểm kênh thuộc mẫu. Biến thừa bỏ qua; biến của bản triển khai lấy từ d (giá trị trong vars bị
// thay); biến thiếu trả trong missing (sắp theo tên) và khi đó title, body rỗng.
func (v Version) PreviewChannel(channel string, vars map[string]string, d Deployment) (title, body string, missing []string) {
	vars = v.withDeployment(vars, d)
	for _, p := range v.Placeholders {
		if _, ok := vars[p]; !ok {
			missing = append(missing, p)
		}
	}
	if len(missing) > 0 {
		sort.Strings(missing)
		return "", "", missing
	}
	body = v.Body
	if (channel == "sms" || channel == "zalo") && strings.TrimSpace(v.ShortBody) != "" {
		body = v.ShortBody
	}
	return fill(v.Title, vars), fill(body, vars), []string{}
}

// Preview dựng cả ba phần nội dung với dữ liệu mẫu (không gửi, không kiểm kênh). vars như Render.
func (v Version) Preview(vars map[string]string, d Deployment) (title, body, shortBody string, err error) {
	if err := v.CheckVars(vars); err != nil {
		return "", "", "", err
	}
	vars = v.withDeployment(vars, d)
	return fill(v.Title, vars), fill(v.Body, vars), fill(v.ShortBody, vars), nil
}

func fill(s string, vars map[string]string) string {
	return placeholderPattern.ReplaceAllStringFunc(s, func(m string) string {
		return vars[placeholderPattern.FindStringSubmatch(m)[1]]
	})
}

// CheckVars kiểm biến thay thế do người gọi cung cấp: đúng danh sách placeholders trừ biến của bản
// triển khai (người gọi cung cấp biến của bản triển khai là thừa), không rỗng, không quá dài, không
// chứa cú pháp mẫu hay dữ liệu cá nhân.
func (v Version) CheckVars(vars map[string]string) error {
	var missing, extra []string
	for _, p := range v.Placeholders {
		if _, ok := vars[p]; !ok && !IsDeploymentPlaceholder(p) {
			missing = append(missing, p)
		}
	}
	for k := range vars {
		if !slices.Contains(v.Placeholders, k) || IsDeploymentPlaceholder(k) {
			extra = append(extra, k)
		}
	}
	if len(missing) > 0 || len(extra) > 0 {
		sort.Strings(missing)
		sort.Strings(extra)
		return fmt.Errorf("%w %s: thiếu %v, thừa %v", ErrVariables, v.Key(), missing, extra)
	}
	for k, val := range vars {
		if strings.TrimSpace(val) == "" || utf8.RuneCountInString(val) > MaxValueRunes || strings.Contains(val, "{{") {
			return fmt.Errorf("%w %s: biến %s rỗng, quá %d ký tự hoặc chứa cú pháp mẫu", ErrVariables, v.Key(), k, MaxValueRunes)
		}
		if pii.Contains(val) {
			return fmt.Errorf("%w: biến %s của %s", ErrPersonalDataValue, k, v.Key())
		}
	}
	return nil
}
