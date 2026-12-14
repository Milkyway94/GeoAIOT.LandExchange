package main

// Kịch bản của giả lập Kho bạc, khớp năm nhóm lỗi ở docs/05 mục 5.9 và lỗi hàng đợi e_treasury_ref ở mục 5.10.
// Chọn bằng header X-Mock-Scenario (từng lời gọi, ưu tiên), PUT /mock/scenario (mặc định lúc chạy) hoặc biến
// TREASURY_MOCK_SCENARIO (mặc định lúc khởi động).

import (
	"net/http"
	"sort"
	"strconv"
	"sync"
)

const (
	HeaderScenario  = "X-Mock-Scenario"
	HeaderTarget    = "X-Mock-Target"     // giới hạn kịch bản lệch dữ liệu cho một treasury_ref
	HeaderFailCount = "X-Mock-Fail-Count" // số lần lỗi trước khi thành công, kịch bản flaky
	HeaderRequestID = "X-Request-Id"

	ScenarioNormal = "normal"
	// transport
	ScenarioTimeout = "timeout"
	ScenarioSlow    = "slow"
	ScenarioHTTP500 = "http_500"
	ScenarioHTTP502 = "http_502"
	ScenarioHTTP503 = "http_503"
	ScenarioHTTP504 = "http_504"
	ScenarioFlaky   = "flaky"
	// rate_limit
	ScenarioHTTP429 = "http_429"
	// auth
	ScenarioHTTP401 = "http_401"
	ScenarioHTTP403 = "http_403"
	// contract
	ScenarioContract = "contract"
	// data_conflict: chỉ áp vào sao kê (đối soát treasury_reconcile)
	ScenarioMemoMismatch   = "memo_mismatch"   // nội dung chuyển khoản không chứa mã hồ sơ → e_treasury_ref
	ScenarioAmountMismatch = "amount_mismatch" // số tiền sao kê lệch khoản phải thu → reconciliation amount_mismatch
	ScenarioMissingEntry   = "missing_entry"   // sao kê thiếu giao dịch đã có trên sàn → missing_in_treasury
	// nghiệp vụ: Kho bạc từ chối đề nghị giải ngân, hoàn trả (422)
	ScenarioDisbursementRejected = "disbursement_rejected"
)

var errorClass = map[string]string{
	ScenarioNormal: "", ScenarioSlow: "",
	ScenarioTimeout: "transport", ScenarioHTTP500: "transport", ScenarioHTTP502: "transport",
	ScenarioHTTP503: "transport", ScenarioHTTP504: "transport", ScenarioFlaky: "transport",
	ScenarioHTTP429: "rate_limit",
	ScenarioHTTP401: "auth", ScenarioHTTP403: "auth",
	ScenarioContract:             "contract",
	ScenarioMemoMismatch:         "data_conflict",
	ScenarioAmountMismatch:       "data_conflict",
	ScenarioMissingEntry:         "data_conflict",
	ScenarioDisbursementRejected: "",
	// Chỉ áp cho thông báo biến động của /mock/deposits (T3.1).
	ScenarioWebhookBadSignature: "",
	ScenarioWebhookDuplicate:    "",
}

var statusOf = map[string]int{
	ScenarioHTTP500: http.StatusInternalServerError,
	ScenarioHTTP502: http.StatusBadGateway,
	ScenarioHTTP503: http.StatusServiceUnavailable,
	ScenarioHTTP504: http.StatusGatewayTimeout,
}

// KnownScenarios trả danh sách kịch bản đã sắp.
func KnownScenarios() []string {
	out := make([]string, 0, len(errorClass))
	for k := range errorClass {
		out = append(out, k)
	}
	sort.Strings(out)
	return out
}

func isKnown(s string) bool { _, ok := errorClass[s]; return ok }

// flakyCounter đếm số lần đã gọi theo X-Request-Id cho kịch bản flaky.
type flakyCounter struct {
	mu   sync.Mutex
	seen map[string]int
}

func newFlakyCounter() *flakyCounter { return &flakyCounter{seen: map[string]int{}} }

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
