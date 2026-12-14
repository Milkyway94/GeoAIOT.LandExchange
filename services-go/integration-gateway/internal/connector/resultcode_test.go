package connector

import (
	"testing"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
)

// Mọi tổ hợp kết quả một lần gọi ra phải cho mã thuộc danh mục QT-IL10 (IntegrationResultCode).
func TestResultCodeInCatalog(t *testing.T) {
	classes := []ilis.Class{"", ilis.ClassTransport, ilis.ClassRateLimit, ilis.ClassAuth, ilis.ClassContract, ilis.ClassNotFound}
	for _, c := range classes {
		for _, st := range []int{0, 200, 201, 204, 302, 400, 404, 409, 422, 429, 500, 503, 504} {
			for _, to := range []bool{false, true} {
				code := resultCode(attemptResult{class: c, status: st, timeout: to})
				if !resultcode.Valid(code) {
					t.Errorf("class=%q status=%d timeout=%v → %q ngoài danh mục", c, st, to, code)
				}
			}
		}
	}
	cases := []struct {
		in   attemptResult
		want string
	}{
		{attemptResult{status: 200}, resultcode.OK},
		{attemptResult{status: 409}, "http_409"},
		{attemptResult{class: ilis.ClassNotFound, status: 404}, resultcode.NotFound},
		{attemptResult{class: ilis.ClassContract, status: 200}, resultcode.SchemaError},
		{attemptResult{class: ilis.ClassTransport, status: 503}, "http_503"},
		{attemptResult{class: ilis.ClassTransport, timeout: true}, resultcode.Timeout},
		{attemptResult{class: ilis.ClassTransport}, resultcode.NetworkError},
	}
	for _, c := range cases {
		if got := resultCode(c.in); got != c.want {
			t.Errorf("%+v → %q, muốn %q", c.in, got, c.want)
		}
	}
}
