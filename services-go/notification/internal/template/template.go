// Package template giữ mẫu thông báo theo phiên bản và dựng nội dung từ mẫu.
//
// Quy tắc (docs/02 mục 4 dòng notification-service: "mẫu thông báo theo phiên bản"; AC-007
// "phiên bản đã phát hành không sửa trực tiếp"; luật riêng của task: "không gửi dữ liệu cá nhân
// ngoài mẫu đã duyệt"):
//   - Mỗi phiên bản là một bản ghi bất biến (mã, số phiên bản). Đổi nội dung là thêm phiên bản
//     mới, không sửa phiên bản cũ. Tệp versions.lock giữ băm SHA-256 của mọi phiên bản đã
//     phát hành; kiểm thử thất bại nếu nội dung một phiên bản đã khoá bị sửa hay bị xoá.
//   - Chỉ dùng phiên bản published; phiên bản withdrawn không gửi được nữa nhưng giữ lại.
//   - Biến thay thế phải khớp đúng danh sách khai báo của phiên bản: thiếu hay thừa đều lỗi.
//     Giá trị biến không được chứa số định danh, số điện thoại, thư điện tử (kiểm bằng bộ nhận
//     dạng của libs/go/log): nội dung gửi đi không mang dữ liệu cá nhân ngoài mẫu đã duyệt.
//
// CẦN CHỐT: T2.4-TEMPLATE-STORE — docs/04 mục 3 đặt /admin/templates/** (soạn, phát hành mẫu
// thông báo) ở notification-service, nhưng bảng mẫu (document_template kind notification_template,
// document_template_version) nằm ở schema document, svc_notification không có quyền đọc, và
// document_template_version chỉ có một cột body (không có tiêu đề, bản ngắn cho SMS/Zalo). Tới
// khi chốt, mẫu là tệp trong mã nguồn (catalog/), phát hành bằng quy trình duyệt mã.
package template

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"regexp"
	"slices"
	"sort"
	"strings"
	"time"
	"unicode/utf8"

	"gddd-cantho/services-go/notification/internal/pii"
)

// Trạng thái phiên bản: giá trị của enum publishable_content_status (db/common V001). Danh mục
// dựng sẵn không chứa bản nháp.
const (
	StatusPublished = "published"
	StatusWithdrawn = "withdrawn"
)

// Topics là giá trị hợp lệ của notification.topic (chk_notif_topic, db/notification V001).
var Topics = []string{"case_state", "supplement", "financial", "area_news"}

// Channels là enum notification_channel (db/common V001).
var Channels = []string{"zalo", "sms", "email", "in_app"}

// MaxValueRunes là độ dài tối đa một giá trị biến. Đề xuất của task T2.4 (chặn chèn văn bản tự do
// vào mẫu).
const MaxValueRunes = 500

// Version là một phiên bản mẫu thông báo.
type Version struct {
	Code          string    `json:"code"`
	VersionNo     int       `json:"version_no"`
	Status        string    `json:"status"`
	Topic         string    `json:"topic"`
	EffectiveFrom time.Time `json:"effective_from"`
	Placeholders  []string  `json:"placeholders"`
	// Title là tiêu đề trong ứng dụng và tiêu đề thư điện tử.
	Title string `json:"title"`
	// Body là nội dung đầy đủ: trong ứng dụng, thư điện tử.
	Body string `json:"body"`
	// ShortBody là nội dung ngắn cho SMS và Zalo.
	ShortBody string `json:"short_body"`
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
	ErrUnknownTemplate   = errors.New("mẫu thông báo không có")
	ErrVersionNotUsable  = errors.New("phiên bản mẫu không dùng được (đã thu hồi hoặc chưa hiệu lực)")
	ErrVariables         = errors.New("biến thay thế không khớp mẫu")
	ErrPersonalDataValue = errors.New("giá trị biến chứa dữ liệu cá nhân ngoài mẫu đã duyệt")
	ErrUnknownChannel    = errors.New("kênh không thuộc enum notification_channel")
)

var placeholderPattern = regexp.MustCompile(`\{\{([a-z][a-z0-9_]*)\}\}`)

// Hash là SHA-256 của phần nội dung (không gồm trạng thái: thu hồi không đổi nội dung).
func (v Version) Hash() string {
	content := struct {
		Code          string   `json:"code"`
		VersionNo     int      `json:"version_no"`
		Topic         string   `json:"topic"`
		EffectiveFrom string   `json:"effective_from"`
		Placeholders  []string `json:"placeholders"`
		Title         string   `json:"title"`
		Body          string   `json:"body"`
		ShortBody     string   `json:"short_body"`
	}{v.Code, v.VersionNo, v.Topic, v.EffectiveFrom.UTC().Format(time.RFC3339), v.Placeholders, v.Title, v.Body, v.ShortBody}
	raw, _ := json.Marshal(content)
	sum := sha256.Sum256(raw)
	return hex.EncodeToString(sum[:])
}

// Key là "<code>@v<số phiên bản>".
func (v Version) Key() string { return fmt.Sprintf("%s@v%d", v.Code, v.VersionNo) }

func (v Version) validate() error {
	var problems []string
	if v.Code == "" || v.VersionNo < 1 {
		problems = append(problems, "thiếu mã hoặc số phiên bản")
	}
	if v.Status != StatusPublished && v.Status != StatusWithdrawn {
		problems = append(problems, "trạng thái phải là published hoặc withdrawn")
	}
	if !slices.Contains(Topics, v.Topic) {
		problems = append(problems, "topic không hợp lệ: "+v.Topic)
	}
	if v.EffectiveFrom.IsZero() {
		problems = append(problems, "thiếu effective_from")
	}
	if strings.TrimSpace(v.Title) == "" || strings.TrimSpace(v.Body) == "" || strings.TrimSpace(v.ShortBody) == "" {
		problems = append(problems, "thiếu title, body hoặc short_body")
	}
	used := map[string]bool{}
	for _, s := range []string{v.Title, v.Body, v.ShortBody} {
		for _, m := range placeholderPattern.FindAllStringSubmatch(s, -1) {
			used[m[1]] = true
		}
	}
	for name := range used {
		if !slices.Contains(v.Placeholders, name) {
			problems = append(problems, "biến chưa khai báo: "+name)
		}
	}
	for _, name := range v.Placeholders {
		if !used[name] {
			problems = append(problems, "biến khai báo mà không dùng: "+name)
		}
	}
	if len(problems) > 0 {
		sort.Strings(problems)
		return fmt.Errorf("mẫu %s: %s", v.Key(), strings.Join(problems, "; "))
	}
	return nil
}

// Registry là danh mục phiên bản mẫu, chỉ đọc sau khi dựng.
type Registry struct {
	byCode map[string][]Version
}

// NewRegistry kiểm và dựng danh mục.
func NewRegistry(versions []Version) (*Registry, error) {
	r := &Registry{byCode: map[string][]Version{}}
	seen := map[string]bool{}
	for _, v := range versions {
		if err := v.validate(); err != nil {
			return nil, err
		}
		if seen[v.Key()] {
			return nil, fmt.Errorf("mẫu %s khai báo hai lần", v.Key())
		}
		seen[v.Key()] = true
		r.byCode[v.Code] = append(r.byCode[v.Code], v)
	}
	for code := range r.byCode {
		vs := r.byCode[code]
		sort.Slice(vs, func(i, j int) bool { return vs[i].VersionNo < vs[j].VersionNo })
	}
	return r, nil
}

// Versions trả mọi phiên bản (để kiểm khoá).
func (r *Registry) Versions() []Version {
	var out []Version
	for _, vs := range r.byCode {
		out = append(out, vs...)
	}
	sort.Slice(out, func(i, j int) bool { return out[i].Key() < out[j].Key() })
	return out
}

// Resolve chọn phiên bản: pinned > 0 thì đúng phiên bản đó (phải published và đã hiệu lực);
// pinned = 0 thì phiên bản published có số lớn nhất đã hiệu lực tại thời điểm at.
func (r *Registry) Resolve(code string, pinned int, at time.Time) (Version, error) {
	vs, ok := r.byCode[code]
	if !ok {
		return Version{}, fmt.Errorf("%w: %s", ErrUnknownTemplate, code)
	}
	if pinned > 0 {
		for _, v := range vs {
			if v.VersionNo == pinned {
				if v.Status != StatusPublished || v.EffectiveFrom.After(at) {
					return Version{}, fmt.Errorf("%w: %s", ErrVersionNotUsable, v.Key())
				}
				return v, nil
			}
		}
		return Version{}, fmt.Errorf("%w: %s@v%d", ErrUnknownTemplate, code, pinned)
	}
	for i := len(vs) - 1; i >= 0; i-- {
		if vs[i].Status == StatusPublished && !vs[i].EffectiveFrom.After(at) {
			return vs[i], nil
		}
	}
	return Version{}, fmt.Errorf("%w: %s không có phiên bản đang phát hành", ErrVersionNotUsable, code)
}

// Render dựng nội dung cho kênh. vars phải khớp đúng Placeholders.
func (v Version) Render(channel string, vars map[string]string) (Rendered, error) {
	if !slices.Contains(Channels, channel) {
		return Rendered{}, fmt.Errorf("%w: %s", ErrUnknownChannel, channel)
	}
	if err := v.checkVars(vars); err != nil {
		return Rendered{}, err
	}
	body := v.Body
	if channel == "sms" || channel == "zalo" {
		body = v.ShortBody
	}
	fill := func(s string) string {
		return placeholderPattern.ReplaceAllStringFunc(s, func(m string) string {
			return vars[placeholderPattern.FindStringSubmatch(m)[1]]
		})
	}
	return Rendered{Code: v.Code, VersionNo: v.VersionNo, Topic: v.Topic, Title: fill(v.Title), Body: fill(body)}, nil
}

func (v Version) checkVars(vars map[string]string) error {
	var missing, extra []string
	for _, p := range v.Placeholders {
		if _, ok := vars[p]; !ok {
			missing = append(missing, p)
		}
	}
	for k := range vars {
		if !slices.Contains(v.Placeholders, k) {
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
