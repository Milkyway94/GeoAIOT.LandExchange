package ilis

import (
	"net/url"
	"sort"
	"strings"

	golog "gddd-cantho/libs/go/log"
)

// maskedPlaceholder thay giá trị bị che trong đường dẫn ghi nhật ký.
const maskedPlaceholder = "•"

// queryKeysKept là tham số truy vấn không chứa dữ liệu cá nhân, giữ nguyên giá trị khi ghi
// integration_call_log.request_path_masked. Tham số khác chỉ giữ tên, giá trị bị che.
var queryKeysKept = map[string]bool{"page_size": true, "since": true, "admin_unit_code": true}

// MaskPath dựng request_path_masked: đường dẫn theo mẫu (đoạn biến thay bằng tên trường, ví
// dụ {certificate_no}), tham số truy vấn chỉ giữ giá trị trong queryKeysKept, rồi qua bộ che
// CCCD, số điện thoại, email của libs/go/log. Che trước khi ghi, không ghi rồi che (docs/03
// mục 10.25 chỗ 2; docs/09 mục 9.11).
func MaskPath(template string, query url.Values) string {
	out := template
	if len(query) > 0 {
		keys := make([]string, 0, len(query))
		for k := range query {
			keys = append(keys, k)
		}
		sort.Strings(keys)
		parts := make([]string, 0, len(keys))
		for _, k := range keys {
			v := maskedPlaceholder
			if queryKeysKept[k] {
				v = query.Get(k)
			}
			parts = append(parts, url.QueryEscape(k)+"="+v)
		}
		out += "?" + strings.Join(parts, "&")
	}
	return golog.RedactString(out)
}
