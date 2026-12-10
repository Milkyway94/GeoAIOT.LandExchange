package main

// Kịch bản của giả lập, khớp năm nhóm lỗi ở docs/05 mục 5.9 (transport, rate_limit, auth,
// contract, data_conflict) và bốn loại lỗi hàng đợi ở mục 5.10 phần đầu nối iLIS.
// Chọn bằng header X-Mock-Scenario (ưu tiên) hoặc biến ILIS_MOCK_SCENARIO (mặc định toàn cục).

import (
	"net/http"
	"sort"
	"strconv"
	"sync"
)

const (
	HeaderScenario  = "X-Mock-Scenario"
	HeaderTarget    = "X-Mock-Target"     // chỉ áp kịch bản lệch dữ liệu cho một ilis_parcel_id
	HeaderFailCount = "X-Mock-Fail-Count" // số lần lỗi trước khi thành công, kịch bản flaky
	HeaderRequestID = "X-Request-Id"

	ScenarioNormal = "normal"
	// transport
	ScenarioTimeout = "timeout"
	ScenarioSlow    = "slow" // vượt ngưỡng cảnh báo 1.000 ms (docs/05 mục 5.1), đầu nối thành degraded
	ScenarioHTTP500 = "http_500"
	ScenarioHTTP502 = "http_502"
	ScenarioHTTP503 = "http_503"
	ScenarioHTTP504 = "http_504"
	ScenarioFlaky   = "flaky" // 503 cho N lần đầu cùng X-Request-Id, sau đó bình thường
	// rate_limit
	ScenarioHTTP429 = "http_429"
	// auth
	ScenarioHTTP401 = "http_401"
	ScenarioHTTP403 = "http_403"
	// contract
	ScenarioContract = "contract"
	// data_conflict -> sync_error_code
	ScenarioDriftOwner   = "drift_owner"    // e_mismatch_owner
	ScenarioDriftArea    = "drift_area"     // e_area_diff
	ScenarioDriftAddress = "drift_address"  // e_addr_unresolved
	ScenarioCertNotFound = "cert_not_found" // e_cert_not_found
)

// errorClass là nhóm lỗi docs/05 mục 5.9 mà kịch bản giả lập; trả ở header X-Mock-Error-Class
// để test của service đối chiếu được.
var errorClass = map[string]string{
	ScenarioNormal: "", ScenarioSlow: "",
	ScenarioTimeout: "transport", ScenarioHTTP500: "transport", ScenarioHTTP502: "transport",
	ScenarioHTTP503: "transport", ScenarioHTTP504: "transport", ScenarioFlaky: "transport",
	ScenarioHTTP429: "rate_limit",
	ScenarioHTTP401: "auth", ScenarioHTTP403: "auth",
	ScenarioContract:     "contract",
	ScenarioDriftOwner:   "data_conflict",
	ScenarioDriftArea:    "data_conflict",
	ScenarioDriftAddress: "data_conflict",
	ScenarioCertNotFound: "data_conflict",
}

var statusOf = map[string]int{
	ScenarioHTTP500: http.StatusInternalServerError,
	ScenarioHTTP502: http.StatusBadGateway,
	ScenarioHTTP503: http.StatusServiceUnavailable,
	ScenarioHTTP504: http.StatusGatewayTimeout,
	ScenarioHTTP429: http.StatusTooManyRequests,
	ScenarioHTTP401: http.StatusUnauthorized,
	ScenarioHTTP403: http.StatusForbidden,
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

func isDrift(s string) bool {
	return s == ScenarioDriftOwner || s == ScenarioDriftArea || s == ScenarioDriftAddress
}

// flakyCounter đếm số lần đã gọi theo X-Request-Id cho kịch bản flaky.
type flakyCounter struct {
	mu   sync.Mutex
	seen map[string]int
}

func newFlakyCounter() *flakyCounter { return &flakyCounter{seen: map[string]int{}} }

// shouldFail tăng bộ đếm và trả true khi lần gọi này còn trong số lần phải lỗi.
func (f *flakyCounter) shouldFail(requestID string, failCount int) bool {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.seen[requestID]++
	return f.seen[requestID] <= failCount
}

func parseFailCount(raw string, def int) int {
	if raw == "" {
		return def
	}
	n, err := strconv.Atoi(raw)
	if err != nil || n < 0 {
		return def
	}
	return n
}
