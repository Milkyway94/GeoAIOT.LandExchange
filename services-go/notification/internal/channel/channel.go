// Package channel gửi thông báo ra kênh ngoài: Zalo (ZNS), SMS brandname, thư điện tử (SMTP).
// Kênh trong ứng dụng (in_app) không gửi ra ngoài: bản ghi notification chính là thông báo.
//
// Mọi lời gọi ở máy phát triển và kiểm thử đi tới giả lập (infra/mocks/zalo, infra/mocks/sms,
// mailpit cho thư điện tử); docs/13 mục 13.4 luật 6.
//
// Phân loại lỗi để consumer quyết thử lại hay đưa thẳng vào dead letter:
//   - lỗi mạng, hết thời hạn, HTTP 429 và 5xx, SMTP 4xx: tạm thời, trả lỗi thường (thử lại);
//   - HTTP 4xx khác, ZNS error khác 0, SMTP 5xx, địa chỉ sai dạng: retry.Permanent.
//
// SMS chỉ là kênh thông báo. Không có đường nào dùng SMS làm yếu tố đăng nhập (CLAUDE.md ràng
// buộc 4).
package channel

import (
	"context"
	"errors"
	"fmt"
	"regexp"
	"strings"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/retry"
)

// Message là một thông báo đã dựng xong, gửi tới một địa chỉ.
type Message struct {
	// NotificationID là notification.id, dùng làm khoá chống gửi trùng phía nhà cung cấp
	// (tracking_id của ZNS, client_ref của SMS, Message-ID của thư).
	NotificationID string
	// TemplateKey là "<template_code>@v<N>".
	TemplateKey string
	// Address là số điện thoại (zalo, sms) hoặc thư điện tử (email). Dữ liệu cá nhân: không ghi
	// nhật ký, không lưu CSDL.
	Address string
	Title   string
	Body    string
}

// Sender gửi một thông báo qua một kênh; trả mã tin phía nhà cung cấp.
type Sender interface {
	Send(ctx context.Context, m Message) (providerRef string, err error)
}

// ErrInvalidAddress là địa chỉ sai dạng cho kênh.
var ErrInvalidAddress = errors.New("địa chỉ nhận không hợp lệ cho kênh")

var (
	phonePattern = regexp.MustCompile(`^(\+?84|0)[35789][0-9]{8}$`)
	emailPattern = regexp.MustCompile(`^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}$`)
)

// ValidAddress kiểm địa chỉ theo kênh. in_app không có địa chỉ.
func ValidAddress(ch, addr string) bool {
	switch ch {
	case "zalo", "sms":
		return phonePattern.MatchString(addr)
	case "email":
		return len(addr) <= 254 && emailPattern.MatchString(addr)
	case "in_app":
		return addr == ""
	}
	return false
}

// MaskAddress che địa chỉ để ghi nhật ký (cùng quy tắc với libs/go/log).
func MaskAddress(addr string) string {
	if addr == "" {
		return ""
	}
	if m := golog.RedactString(addr); m != addr {
		return m
	}
	return "[đã che]"
}

// toE164NoPlus đổi 0xxxxxxxxx, +84xxxxxxxxx sang 84xxxxxxxxx (dạng ZNS nhận).
func toE164NoPlus(p string) string {
	p = strings.TrimPrefix(p, "+")
	if strings.HasPrefix(p, "0") {
		return "84" + p[1:]
	}
	return p
}

// classifyHTTP trả lỗi theo mã HTTP: 429, 5xx tạm thời; 4xx khác vĩnh viễn.
func classifyHTTP(provider string, code int, detail string) error {
	err := fmt.Errorf("%s trả HTTP %d: %s", provider, code, golog.RedactString(detail))
	if code == 429 || code >= 500 {
		return err
	}
	return retry.Permanent(err)
}
