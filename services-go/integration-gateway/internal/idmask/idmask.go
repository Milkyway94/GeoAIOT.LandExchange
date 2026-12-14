// Package idmask là mẫu che số định danh duy nhất của integration-gateway (docs/09 mục 9.4 "Một mẫu
// che số định danh cho mọi nơi", task T4.C0, đề xuất của tài liệu). Mọi dạng che số định danh hoặc mã
// số thuế mà service này dựng (owner_ref_masked của ilis.parcel_snapshot_synced, national_id_masked
// trong giá trị đối chiếu của hàng đợi lỗi đồng bộ) đi qua NationalID; dạng che do iLIS gửi không bao
// giờ được chuyển tiếp.
package idmask

import "strings"

// Tham số của mẫu che: giữ KeepHead chữ số đầu, KeepTail chữ số cuối, mỗi chữ số ở giữa thay bằng
// đúng một Char (U+2022), độ dài bằng số gốc; số không quá KeepHead+KeepTail chữ số thì che toàn bộ.
// CẦN CHỐT: CC-222 — docs/09 mục 9.4 muốn số chữ số đầu, cuối là một tham số dùng chung cho mọi
// service; libs/go chưa có hàm hay khoá cấu hình đó. Chưa có trả lời thì giữ 4, 3 và •.
const (
	Char     = "•"
	KeepHead = 4
	KeepTail = 3
)

// NationalID che số định danh hoặc mã số thuế: "092012345417" thành "0920•••••417". Chỉ nhận chuỗi
// toàn chữ số ASCII (bỏ khoảng trắng hai đầu); chuỗi rỗng hoặc có ký tự khác (dấu *, x, •, gạch nối,
// khoảng trắng ở giữa...) trả nil, vì che tiếp một chuỗi đã che kiểu khác cho ra dạng lai sai mẫu.
func NationalID(ref string) *string {
	d := strings.TrimSpace(ref)
	if d == "" || strings.IndexFunc(d, func(r rune) bool { return r < '0' || r > '9' }) >= 0 {
		return nil
	}
	var m string
	if len(d) <= KeepHead+KeepTail {
		m = strings.Repeat(Char, len(d))
	} else {
		m = d[:KeepHead] + strings.Repeat(Char, len(d)-KeepHead-KeepTail) + d[len(d)-KeepTail:]
	}
	return &m
}

// NationalIDOrEmpty như NationalID nhưng trả chuỗi rỗng khi không dựng được dạng che.
func NationalIDOrEmpty(ref string) string {
	if m := NationalID(ref); m != nil {
		return *m
	}
	return ""
}
