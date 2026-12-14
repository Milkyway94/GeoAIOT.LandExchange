// Package resultcode là danh mục integration_call_log.result_code (docs/04 QT-IL10, lược đồ IntegrationResultCode của
// contracts/openapi/integration-gateway.openapi.yaml; task T3.C2, đề xuất). Mọi nơi ghi nhật ký gọi kết nối và bộ lọc
// tuyến quản trị dùng gói này; thêm mã mới phải thêm vào hợp đồng trước.
package resultcode

import (
	"regexp"
	"strconv"
)

// Mã chung và mã của lần gọi ra (outbound).
const (
	OK           = "ok"
	NotFound     = "not_found"
	SchemaError  = "schema_error"
	Timeout      = "timeout"
	NetworkError = "network_error"
	CircuitOpen  = "circuit_open"
)

// Mã riêng của lần nhận vào (inbound, webhook).
const (
	Duplicate        = "duplicate"
	SignatureInvalid = "signature_invalid"
)

// pattern chép nguyên IntegrationResultCode.pattern của hợp đồng OpenAPI.
var pattern = regexp.MustCompile(`^(ok|not_found|schema_error|timeout|network_error|circuit_open|duplicate|signature_invalid|http_[1-5][0-9]{2})$`)

// Valid cho biết code thuộc danh mục (khớp chính xác, phân biệt hoa thường).
func Valid(code string) bool { return pattern.MatchString(code) }

// HTTP trả http_<mã> cho mã HTTP đối tác trả (100–599). Mã ngoài dải không thuộc danh mục: coi là lỗi giao thức
// mạng (network_error) để không ghi mã ngoài hợp đồng.
func HTTP(status int) string {
	if status < 100 || status > 599 {
		return NetworkError
	}
	return "http_" + strconv.Itoa(status)
}
