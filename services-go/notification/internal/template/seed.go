package template

import (
	"bytes"
	"embed"
	"encoding/json"
	"fmt"
	"path"
	"slices"
	"sort"
)

// Dữ liệu khởi tạo mẫu thông báo: mỗi tệp seed/<code>.json là đầu mục cộng nội dung BẢN NHÁP
// phiên bản 1. Lệnh nạp của service (notification-service -seed-templates) ghi đầu mục và bản
// nháp khi mẫu chưa có phiên bản nào; bản nháp chỉ thành phiên bản dùng được sau khi một cán bộ
// khác người soạn phát hành qua POST /admin/templates/{code}/drafts/{draft_id}/publish (QT-TP1,
// QT-TP2). Lệnh nạp không bao giờ phát hành và không sửa mẫu đã có phiên bản.
//
// Không nạp bằng migration vì db/ thuộc contract-owner (docs/13 mục 13.4).
//
// Mẫu khởi tạo không viết cứng giá trị riêng của địa phương: tên sàn, văn phòng đăng ký, tổng đài là biến của bản
// triển khai (deployment.go), service điền từ cấu hình lúc gửi (M-22). Lệnh nạp không sửa mẫu đã có phiên bản, nên
// đổi câu chữ ở đây chỉ áp cho cụm mới; cụm đã có phiên bản đổi câu chữ bằng bản nháp mới qua /admin/templates.
//
// CẦN CHỐT: T2.4-TEMPLATE-CONTENT — câu chữ là đề xuất, chờ Văn phòng Đăng ký đất đai duyệt.
//
//go:embed seed/*.json
var seedFS embed.FS

// Seed là một mẫu khởi tạo.
type Seed struct {
	Code         string            `json:"code"`
	Name         string            `json:"name"`
	Topic        string            `json:"topic"`
	Channels     []string          `json:"channels"`
	Description  string            `json:"description"`
	Placeholders []string          `json:"placeholders"`
	Title        string            `json:"title"`
	Body         string            `json:"body"`
	ShortBody    string            `json:"short_body"`
	SampleData   map[string]string `json:"sample_data"`
	ChangeNote   string            `json:"change_note"`
	// ReplacesTopic là chủ đề tạm mà lần nạp trước đã ghi vào đầu mục (T4.11 ghi case_state cho hai mẫu hạn yêu
	// cầu của chủ thể dữ liệu vì chk_nt_topic chưa có privacy_request). Đầu mục đã có mang đúng giá trị này thì
	// lệnh nạp đổi sang Topic (db/notification V005, task T4.17); không đụng nội dung phiên bản. Rỗng: không đổi.
	ReplacesTopic string `json:"replaces_topic,omitempty"`
}

// Version trả nội dung bản nháp của mẫu khởi tạo.
func (s Seed) Version() Version {
	return Version{Code: s.Code, VersionNo: 1, Status: StatusDraft, Topic: s.Topic, Channels: s.Channels,
		Placeholders: s.Placeholders, Title: s.Title, Body: s.Body, ShortBody: s.ShortBody}
}

// Validate kiểm một mẫu khởi tạo như bản nháp soạn qua API.
func (s Seed) Validate() error {
	if err := ValidateHeader(s.Code, s.Name, s.Topic, s.Channels); err != nil {
		return err
	}
	if s.ReplacesTopic != "" && (s.ReplacesTopic == s.Topic || !slices.Contains(Topics, s.ReplacesTopic)) {
		return fmt.Errorf("%w: mẫu %s có replaces_topic %q không hợp lệ", ErrInvalidDraftFields, s.Code, s.ReplacesTopic)
	}
	if err := ValidateContent(s.Version(), s.Channels); err != nil {
		return fmt.Errorf("mẫu %s: %w", s.Code, err)
	}
	// Mẫu khởi tạo phải có sample_data đủ và đúng biến để xem thử ngay sau khi nạp.
	if _, _, _, err := s.Version().Preview(s.SampleData, Deployment{}); err != nil {
		return fmt.Errorf("%w: mẫu %s, sample_data: %v", ErrInvalidDraftFields, s.Code, err)
	}
	return nil
}

// ValidateHeader kiểm đầu mục (chk_nt_code, chk_nt_topic, chk_nt_channels).
func ValidateHeader(code, name, topic string, channels []string) error {
	switch {
	case !CodePattern.MatchString(code):
		return fmt.Errorf("%w: mã mẫu %q sai dạng", ErrInvalidDraftFields, code)
	case name == "":
		return fmt.Errorf("%w: mẫu %s thiếu tên", ErrInvalidDraftFields, code)
	case !slices.Contains(Topics, topic):
		return fmt.Errorf("%w: mẫu %s có topic %q không hợp lệ", ErrInvalidDraftFields, code, topic)
	case len(channels) == 0:
		return fmt.Errorf("%w: mẫu %s không có kênh", ErrInvalidDraftFields, code)
	}
	for _, c := range channels {
		if !slices.Contains(Channels, c) {
			return fmt.Errorf("%w: mẫu %s có kênh %q", ErrInvalidDraftFields, code, c)
		}
	}
	return nil
}

// ValidateSample kiểm dữ liệu mẫu lưu kèm bản nháp: giá trị đọc được (SampleValues), không dữ liệu
// cá nhân. Thiếu hay thừa biến được: xem thử báo biến thiếu (422), biến thừa bỏ qua.
func ValidateSample(sample map[string]any) error {
	_, err := SampleValues(sample)
	return err
}

// Seeds đọc và kiểm mọi mẫu khởi tạo, sắp theo mã.
func Seeds() ([]Seed, error) {
	entries, err := seedFS.ReadDir("seed")
	if err != nil {
		return nil, fmt.Errorf("đọc mẫu khởi tạo: %w", err)
	}
	var out []Seed
	for _, e := range entries {
		if path.Ext(e.Name()) != ".json" {
			continue
		}
		raw, err := seedFS.ReadFile("seed/" + e.Name())
		if err != nil {
			return nil, err
		}
		var s Seed
		dec := json.NewDecoder(bytes.NewReader(raw))
		dec.DisallowUnknownFields()
		if err := dec.Decode(&s); err != nil {
			return nil, fmt.Errorf("đọc mẫu %s: %w", e.Name(), err)
		}
		if s.Code+".json" != e.Name() {
			return nil, fmt.Errorf("tệp %s phải tên %s.json", e.Name(), s.Code)
		}
		if err := s.Validate(); err != nil {
			return nil, err
		}
		out = append(out, s)
	}
	sort.Slice(out, func(i, j int) bool { return out[i].Code < out[j].Code })
	return out, nil
}
