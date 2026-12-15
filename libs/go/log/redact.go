package log

import (
	"regexp"
	"strings"

	"gddd-cantho/libs/go/masking"
)

// Bộ lọc che dữ liệu cá nhân trong nhật ký kỹ thuật. Nhật ký kỹ thuật không được chứa dữ liệu
// cá nhân dạng rõ (docs/09 mục 9.11 "Nhật ký gọi kết nối"; docs/04 QT-E3). Bộ lọc che theo hai lớp:
//   - theo tên khoá: khoá nằm trong sensitiveKeys bị thay toàn bộ giá trị;
//   - theo mẫu trong mọi chuỗi (kể cả msg): số định danh 12 chữ số (CCCD), số điện thoại di
//     động Việt Nam, địa chỉ email.
//
// Chủ ý che thừa hơn che thiếu: mọi dãy đúng 12 chữ số đứng riêng đều bị che, kể cả khi đó là
// số tiền 12 chữ số. Số tiền và mã nghiệp vụ nên ghi trong thuộc tính riêng có tên rõ.

const (
	maskChar = "•"
	// redacted thay toàn bộ giá trị của khoá nhạy cảm.
	redacted = "[đã che]"
)

// sensitiveKeys là tên khoá (so chữ thường) bị che toàn bộ giá trị.
var sensitiveKeys = map[string]struct{}{
	"national_id":     {},
	"national_id_enc": {},
	"cccd":            {},
	"phone":           {},
	"phone_number":    {},
	"email":           {},
	"password":        {},
	"secret":          {},
	"token":           {},
	"access_token":    {},
	"refresh_token":   {},
	"authorization":   {},
	"cookie":          {},
	"full_name":       {},
	"client_ip":       {},
}

var (
	// cccdPattern: đúng 12 chữ số, không dính chữ số khác ở hai bên.
	cccdPattern = regexp.MustCompile(`(^|[^0-9])([0-9]{12})($|[^0-9])`)
	// phonePattern: di động Việt Nam 0xxxxxxxxx hoặc +84/84 xxxxxxxxx (đầu số 3,5,7,8,9).
	phonePattern = regexp.MustCompile(`(^|[^0-9+])((?:\+?84|0)[35789][0-9]{8})($|[^0-9])`)
	emailPattern = regexp.MustCompile(`[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}`)
)

// IsSensitiveKey cho biết khoá có bị che toàn bộ không.
func IsSensitiveKey(key string) bool {
	_, ok := sensitiveKeys[strings.ToLower(key)]
	return ok
}

// RedactString che CCCD, số điện thoại và email trong chuỗi.
func RedactString(s string) string {
	if s == "" {
		return s
	}
	s = emailPattern.ReplaceAllStringFunc(s, maskEmail)
	s = replaceGroup(cccdPattern, s, maskNationalID)
	s = replaceGroup(phonePattern, s, maskPhone)
	return s
}

// replaceGroup thay nhóm 2 của mẫu, giữ nhóm biên 1 và 3. Lặp vì hai lần khớp kề nhau dùng
// chung một ký tự biên.
func replaceGroup(re *regexp.Regexp, s string, mask func(string) string) string {
	for i := 0; i < 4; i++ {
		next := re.ReplaceAllStringFunc(s, func(m string) string {
			sub := re.FindStringSubmatch(m)
			return sub[1] + mask(sub[2]) + sub[3]
		})
		if next == s {
			return s
		}
		s = next
	}
	return s
}

// MaskNationalID che số định danh theo mẫu duy nhất của docs/09 mục 9.4 ("0920•••••417"). Bí danh
// của masking.MaskNationalID để service đã dùng gói log không phải nhập thêm gói.
func MaskNationalID(id string) string {
	return masking.MaskNationalID(id)
}

// maskNationalID dùng đúng mẫu chung cho số định danh gặp trong chuỗi nhật ký.
func maskNationalID(id string) string {
	return masking.MaskNationalID(id)
}

// maskPhone giữ 3 ký tự đầu và 3 chữ số cuối.
func maskPhone(p string) string {
	return p[:3] + strings.Repeat(maskChar, len(p)-6) + p[len(p)-3:]
}

// maskEmail giữ ký tự đầu của phần tên và tên miền.
func maskEmail(e string) string {
	at := strings.LastIndex(e, "@")
	if at <= 0 {
		return redacted
	}
	return e[:1] + strings.Repeat(maskChar, 3) + e[at:]
}
