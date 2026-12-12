// Package pii nhận dạng dữ liệu cá nhân dạng rõ (số định danh 12 số, số điện thoại di động, thư
// điện tử) trong chuỗi, cùng bộ nhận dạng của libs/go/log.
package pii

import (
	"regexp"

	golog "gddd-cantho/libs/go/log"
)

// UUID có nhóm cuối 12 ký tự hex, có thể toàn chữ số và trùng dạng số định danh: bỏ UUID trước
// khi nhận dạng để mã bản ghi không bị coi là dữ liệu cá nhân.
var uuidPattern = regexp.MustCompile(`(?i)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}`)

// Contains cho biết s có chứa dữ liệu cá nhân dạng rõ.
func Contains(s string) bool {
	s = uuidPattern.ReplaceAllString(s, "-")
	return golog.RedactString(s) != s
}
