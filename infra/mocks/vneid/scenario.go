package main

// Kịch bản lỗi của giả lập VNeID, theo năm nhóm lỗi ở docs/05 mục 5.9 (transport, rate_limit,
// auth, contract, data_conflict). Kịch bản áp ở điểm token và userinfo (Keycloak gọi qua kênh sau),
// riêng access_denied áp ở bước công dân đồng ý trên trang VNeID.
//
// Chọn kịch bản, theo thứ tự ưu tiên:
//  1. header X-Mock-Scenario ở lời gọi token, userinfo (kiểm thử gọi thẳng giả lập);
//  2. ô "Kịch bản" trên trang đồng ý (đi qua Keycloak, trình duyệt không đặt được header);
//  3. biến VNEID_MOCK_SCENARIO (mặc định toàn cục).

import (
	"net/http"
	"sort"
)

const (
	HeaderScenario = "X-Mock-Scenario"

	ScenarioNormal = "normal"
	// transport
	ScenarioSlow    = "slow" // vượt ngưỡng cảnh báo 1.000 ms (docs/05 mục 5.1)
	ScenarioTimeout = "timeout"
	ScenarioHTTP500 = "http_500"
	ScenarioHTTP502 = "http_502"
	ScenarioHTTP503 = "http_503"
	ScenarioHTTP504 = "http_504"
	// rate_limit
	ScenarioHTTP429 = "http_429"
	// auth
	ScenarioHTTP401      = "http_401"      // điểm token trả invalid_client
	ScenarioAccessDenied = "access_denied" // công dân từ chối trên VNeID
	// contract
	ScenarioContract     = "contract"      // 200 nhưng id_token, userinfo thiếu claim định danh
	ScenarioBadSignature = "bad_signature" // id_token ký bằng khoá không có trong JWKS
	ScenarioWrongIssuer  = "wrong_issuer"  // id_token mang iss khác
	ScenarioExpired      = "expired"       // id_token đã hết hạn
)

var errorClass = map[string]string{
	ScenarioNormal: "", ScenarioSlow: "",
	ScenarioTimeout: "transport", ScenarioHTTP500: "transport", ScenarioHTTP502: "transport",
	ScenarioHTTP503: "transport", ScenarioHTTP504: "transport",
	ScenarioHTTP429:      "rate_limit",
	ScenarioHTTP401:      "auth",
	ScenarioAccessDenied: "auth",
	ScenarioContract:     "contract",
	ScenarioBadSignature: "contract",
	ScenarioWrongIssuer:  "contract",
	ScenarioExpired:      "contract",
}

var statusOf = map[string]int{
	ScenarioHTTP500: http.StatusInternalServerError,
	ScenarioHTTP502: http.StatusBadGateway,
	ScenarioHTTP503: http.StatusServiceUnavailable,
	ScenarioHTTP504: http.StatusGatewayTimeout,
	ScenarioHTTP429: http.StatusTooManyRequests,
}

func KnownScenarios() []string {
	out := make([]string, 0, len(errorClass))
	for k := range errorClass {
		out = append(out, k)
	}
	sort.Strings(out)
	return out
}

func isKnown(s string) bool { _, ok := errorClass[s]; return ok }

// pick chọn kịch bản theo thứ tự ưu tiên ở đầu tệp; giá trị lạ bị bỏ qua.
func pick(header, stored, def string) string {
	for _, s := range []string{header, stored} {
		if s != "" && isKnown(s) {
			return s
		}
	}
	return def
}
