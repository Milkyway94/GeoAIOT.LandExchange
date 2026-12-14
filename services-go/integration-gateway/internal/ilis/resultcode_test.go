package ilis

import (
	"testing"

	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
)

// Mọi tổ hợp kết quả một lần gọi iLIS phải cho mã thuộc danh mục QT-IL10 (IntegrationResultCode).
func TestResultCodeInCatalog(t *testing.T) {
	for _, c := range []Class{"", ClassTransport, ClassRateLimit, ClassAuth, ClassContract, ClassNotFound} {
		for _, st := range []int{0, 200, 400, 401, 404, 429, 500, 503} {
			for _, to := range []bool{false, true} {
				if code := resultCode(attemptResult{class: c, status: st, timeout: to}); !resultcode.Valid(code) {
					t.Errorf("class=%q status=%d timeout=%v → %q ngoài danh mục", c, st, to, code)
				}
			}
		}
	}
}
