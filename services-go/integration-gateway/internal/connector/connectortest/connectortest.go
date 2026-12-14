// Package connectortest dựng connector.Client trỏ tới máy chủ giả trong kiểm thử đơn vị của các bộ chuyển đổi.
package connectortest

import (
	"context"
	"net/http"
	"net/http/httptest"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
)

type discard struct{}

func (discard) ObserveCall(context.Context, ilis.CallRecord) {}

// New dựng client tới máy chủ giả chạy h; không thử lại để kiểm thử nhanh.
func New(t *testing.T, endpoint string, h http.Handler) *connector.Client {
	t.Helper()
	ts := httptest.NewServer(h)
	t.Cleanup(ts.Close)
	c, err := connector.New(connector.Options{Endpoint: endpoint, BaseURL: ts.URL, Timeout: time.Second, RatePerSec: 1000,
		RateBurst: 1000, Breaker: ilis.NewBreaker(100, time.Minute, time.Now, nil), Observer: discard{}})
	if err != nil {
		t.Fatal(err)
	}
	return c
}

// JSON trả handler luôn đáp status với thân body.
func JSON(status int, body string) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		w.WriteHeader(status)
		_, _ = w.Write([]byte(body))
	})
}
