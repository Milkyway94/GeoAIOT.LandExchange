// Package idmask là cửa vào duy nhất của integration-gateway tới mẫu che số định danh (docs/09 mục 9.4 "Một
// mẫu che số định danh cho mọi nơi", "Hàm che dùng chung"). Mọi dạng che số định danh hoặc mã số thuế mà service
// này dựng (owner_ref_masked của ilis.parcel_snapshot_synced, national_id_masked trong giá trị đối chiếu của hàng
// đợi lỗi đồng bộ) đi qua NationalID; dạng che do iLIS gửi không bao giờ được chuyển tiếp.
//
// Mẫu che (số chữ số đầu, cuối, ký tự che) lấy từ libs/go/masking dùng chung với notification-service và bên
// .NET (task T4.17 chuyển sang, thay bản riêng của T4.11). Gói này chỉ thêm luật riêng của service: chỉ che chuỗi
// toàn chữ số.
package idmask

import (
	"strings"

	"gddd-cantho/libs/go/masking"
)

// NationalID che số định danh hoặc mã số thuế: "092012345417" thành "0920•••••417" (masking.MaskNationalID).
// Chỉ nhận chuỗi toàn chữ số ASCII (bỏ khoảng trắng hai đầu); chuỗi rỗng hoặc có ký tự khác (dấu *, x, •, gạch
// nối, khoảng trắng ở giữa...) trả nil, vì che tiếp một chuỗi đã che kiểu khác cho ra dạng lai sai mẫu.
func NationalID(ref string) *string {
	d := strings.TrimSpace(ref)
	if d == "" || strings.IndexFunc(d, func(r rune) bool { return r < '0' || r > '9' }) >= 0 {
		return nil
	}
	m := masking.MaskNationalID(d)
	return &m
}

// NationalIDOrEmpty như NationalID nhưng trả chuỗi rỗng khi không dựng được dạng che.
func NationalIDOrEmpty(ref string) string {
	if m := NationalID(ref); m != nil {
		return *m
	}
	return ""
}
