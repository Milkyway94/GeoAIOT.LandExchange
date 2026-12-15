// Package masking hiện thực mẫu che số định danh duy nhất của docs/09 mục 9.4 ("Một mẫu che số
// định danh cho mọi nơi", "Hàm che dùng chung"): giữ NationalIDHead chữ số đầu và NationalIDTail
// chữ số cuối, mỗi ký tự ở giữa thay bằng đúng một MaskChar, độ dài bằng độ dài số gốc; số không
// quá NationalIDHead+NationalIDTail chữ số thì che toàn bộ. Mã số thuế tổ chức che cùng cách.
//
// Cùng kết quả với Gddd.DataMasking bên .NET: hai bên kiểm trên libs/testdata/masking/national_id.json.
package masking

import (
	"fmt"
	"strings"
	"unicode"
)

const (
	// MaskChar là ký tự che (U+2022). CẦN CHỐT: CC-222 — ký tự này trong nội dung chuyển khoản qua
	// ngân hàng, Kho bạc; chưa có trả lời thì giữ "•" (docs/09 mục 9.4).
	MaskChar = '•'

	// NationalIDHead, NationalIDTail là tham số dùng chung của mẫu che (4 đầu, 3 cuối, ví dụ
	// 0920•••••417). CẦN CHỐT: CC-222 và mục [CẦN CHỐT] mẫu che ở docs/09 mục 9.4 (Sở Nông nghiệp
	// và Môi trường xác nhận số chữ số hiển thị). Phải bằng head, tail trong
	// libs/testdata/masking/national_id.json và hằng của Gddd.DataMasking.
	NationalIDHead = 4
	NationalIDTail = 3
)

// MaskNationalID che số định danh (hoặc mã số thuế) theo mẫu chung. Bỏ khoảng trắng hai đầu;
// chuỗi rỗng trả về chuỗi rỗng.
func MaskNationalID(id string) string {
	return MaskNationalIDWith(id, NationalIDHead, NationalIDTail)
}

// MaskNationalIDWith che với số ký tự đầu, cuối cho trước (để service đọc tham số từ cấu hình).
// head hoặc tail âm là lỗi lập trình: panic.
func MaskNationalIDWith(id string, head, tail int) string {
	if head < 0 || tail < 0 {
		panic(fmt.Sprintf("masking: head=%d, tail=%d phải không âm", head, tail))
	}
	runes := []rune(strings.TrimSpace(id))
	if len(runes) <= head+tail {
		return strings.Repeat(string(MaskChar), len(runes))
	}
	var b strings.Builder
	b.Grow(len(runes) * 3)
	b.WriteString(string(runes[:head]))
	b.WriteString(strings.Repeat(string(MaskChar), len(runes)-head-tail))
	b.WriteString(string(runes[len(runes)-tail:]))
	return b.String()
}

// NormalizeMaskedNationalID đưa số định danh đã che từ nguồn khác (iLIS, dữ liệu cũ) về đúng mẫu
// chung: bỏ khoảng trắng và dấu chấm chen giữa, giữ NationalIDHead chữ số đầu và NationalIDTail
// chữ số cuối, mỗi ký tự ở giữa thành đúng một MaskChar. Chuỗi toàn chữ số (chưa che) thì che theo
// mẫu. Không đọc được chữ số đầu, cuối, hoặc phần giữa còn chữ số, thì ok = false: bên gọi không
// tự che lại theo cách khác.
func NormalizeMaskedNationalID(masked string) (string, bool) {
	compact := make([]rune, 0, len(masked))
	for _, r := range masked {
		if !unicode.IsSpace(r) && r != '.' {
			compact = append(compact, r)
		}
	}
	if len(compact) <= NationalIDHead+NationalIDTail {
		return "", false
	}
	if allDigits(compact) {
		return MaskNationalID(string(compact)), true
	}
	head := compact[:NationalIDHead]
	tail := compact[len(compact)-NationalIDTail:]
	middle := compact[NationalIDHead : len(compact)-NationalIDTail]
	if !allDigits(head) || !allDigits(tail) || anyDigit(middle) {
		return "", false
	}
	return string(head) + strings.Repeat(string(MaskChar), len(middle)) + string(tail), true
}

func allDigits(rs []rune) bool {
	for _, r := range rs {
		if r < '0' || r > '9' {
			return false
		}
	}
	return true
}

func anyDigit(rs []rune) bool {
	for _, r := range rs {
		if r >= '0' && r <= '9' {
			return true
		}
	}
	return false
}
