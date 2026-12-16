package template

import (
	"errors"
	"fmt"
	"slices"
	"strings"
	"unicode"
	"unicode/utf8"
)

// Biến của bản triển khai: giá trị riêng của địa phương (tên sàn, tên văn phòng đăng ký, tổng đài) không viết cứng
// trong mẫu mà lấy từ cấu hình service lúc dựng nội dung (docs/10 mục 10.8.4 NB-04, M-22). Mẫu dùng như biến thường
// ({{platform_name}}...) và khai báo trong placeholders; người gọi (tác vụ gửi, sample_data) không cung cấp các biến
// này: tác vụ mang biến trùng tên bị từ chối, sample_data mang biến trùng tên bị bỏ qua.
const (
	// VarPlatformName: "Sàn giao dịch đất đai <địa phương>".
	VarPlatformName = "platform_name"
	// VarPlatformShortName: "Sàn GDĐĐ <tên ngắn địa phương>", dùng trong short_body (SMS, Zalo).
	VarPlatformShortName = "platform_short_name"
	// VarRegistryOfficeName: tên Văn phòng Đăng ký đất đai của bản triển khai.
	VarRegistryOfficeName = "registry_office_name"
	// VarSupportHotline: tổng đài hỗ trợ.
	VarSupportHotline = "support_hotline"
)

// DeploymentPlaceholders là các biến do service điền từ cấu hình.
var DeploymentPlaceholders = []string{VarPlatformName, VarPlatformShortName, VarRegistryOfficeName, VarSupportHotline}

// Giá trị trung tính khi bản triển khai không cấu hình: không bịa tên địa phương hay số tổng đài.
const (
	neutralPlatformName       = "Sàn giao dịch đất đai"
	neutralPlatformShortName  = "Sàn GDĐĐ"
	neutralRegistryOfficeName = "Văn phòng Đăng ký đất đai"
	neutralSupportHotline     = "tổng đài hỗ trợ của Văn phòng Đăng ký đất đai"
)

// MaxDeploymentValueRunes là độ dài tối đa một giá trị cấu hình của bản triển khai.
const MaxDeploymentValueRunes = 200

// ErrDeploymentValue: giá trị cấu hình của bản triển khai không dùng được trong mẫu.
var ErrDeploymentValue = errors.New("giá trị cấu hình bản triển khai không hợp lệ")

// Deployment là giá trị riêng của bản triển khai (GDDD_LOCALITY_NAME...). Trường rỗng thì dùng giá trị trung tính.
// Tên khoá và cách ghép trùng web, mobile (LOCALITY_NAME, REGISTRY_OFFICE_NAME, SUPPORT_HOTLINE; T4.27, T4.30):
// chưa đặt REGISTRY_OFFICE_NAME thì "Văn phòng Đăng ký đất đai <địa phương>".
type Deployment struct {
	// LocalityName là tên đầy đủ của địa phương, ví dụ "thành phố <tên>".
	LocalityName string
	// LocalityShortName là tên ngắn cho SMS, Zalo; rỗng thì dùng LocalityName.
	LocalityShortName string
	// RegistryOfficeName là tên Văn phòng Đăng ký đất đai.
	RegistryOfficeName string
	// SupportHotline là tổng đài hỗ trợ (số công khai của cơ quan, không phải dữ liệu cá nhân).
	SupportHotline string
}

// IsDeploymentPlaceholder cho biết name là biến do service điền từ cấu hình.
func IsDeploymentPlaceholder(name string) bool { return slices.Contains(DeploymentPlaceholders, name) }

// Validate kiểm giá trị cấu hình: không quá dài, không chứa cú pháp mẫu hay ký tự điều khiển.
func (d Deployment) Validate() error {
	var p []string
	for k, v := range map[string]string{"GDDD_LOCALITY_NAME": d.LocalityName, "GDDD_LOCALITY_SHORT_NAME": d.LocalityShortName,
		"GDDD_REGISTRY_OFFICE_NAME": d.RegistryOfficeName, "GDDD_SUPPORT_HOTLINE": d.SupportHotline} {
		if utf8.RuneCountInString(v) > MaxDeploymentValueRunes || strings.Contains(v, "{{") ||
			strings.IndexFunc(v, unicode.IsControl) >= 0 {
			p = append(p, fmt.Sprintf("%s quá %d ký tự, chứa {{ hoặc ký tự điều khiển", k, MaxDeploymentValueRunes))
		}
	}
	if len(p) > 0 {
		slices.Sort(p)
		return fmt.Errorf("%w: %s", ErrDeploymentValue, strings.Join(p, "; "))
	}
	return nil
}

// Values trả giá trị mọi biến của bản triển khai, trường chưa cấu hình dùng giá trị trung tính.
func (d Deployment) Values() map[string]string {
	locality := strings.TrimSpace(d.LocalityName)
	short := strings.TrimSpace(d.LocalityShortName)
	if short == "" {
		short = locality
	}
	join := func(prefix, name string) string {
		if name == "" {
			return prefix
		}
		return prefix + " " + name
	}
	or := func(v, neutral string) string {
		if v = strings.TrimSpace(v); v != "" {
			return v
		}
		return neutral
	}
	return map[string]string{
		VarPlatformName:       join(neutralPlatformName, locality),
		VarPlatformShortName:  join(neutralPlatformShortName, short),
		VarRegistryOfficeName: or(d.RegistryOfficeName, join(neutralRegistryOfficeName, locality)),
		VarSupportHotline:     or(d.SupportHotline, neutralSupportHotline),
	}
}

// withDeployment trả bản sao vars cộng biến của bản triển khai mà mẫu khai báo; biến trùng tên trong vars bị thay.
func (v Version) withDeployment(vars map[string]string, d Deployment) map[string]string {
	out := make(map[string]string, len(vars)+len(DeploymentPlaceholders))
	for k, val := range vars {
		if !IsDeploymentPlaceholder(k) {
			out[k] = val
		}
	}
	dv := d.Values()
	for _, p := range v.Placeholders {
		if IsDeploymentPlaceholder(p) {
			out[p] = dv[p]
		}
	}
	return out
}
