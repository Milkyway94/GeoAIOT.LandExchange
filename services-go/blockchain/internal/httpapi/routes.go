// Package httpapi dựng bộ định tuyến HTTP của blockchain-service: /healthz (sống), /readyz (sẵn sàng:
// kết nối CSDL), đường dẫn công khai tra cứu mã xác minh và các tuyến /api/v1/admin/** (gói adminapi).
package httpapi

import (
	"context"
	"net/http"
	"time"
)

// readyTimeout là thời hạn kiểm sẵn sàng.
const readyTimeout = 2 * time.Second

// Routes trả bộ định tuyến; extra gắn thêm tuyến (tuyến quản trị).
func Routes(ready func(context.Context) error, verifyPath string, verify http.Handler, extra ...func(*http.ServeMux)) http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte("ok"))
	})
	mux.HandleFunc("GET /readyz", func(w http.ResponseWriter, r *http.Request) {
		ctx, cancel := context.WithTimeout(r.Context(), readyTimeout)
		defer cancel()
		if err := ready(ctx); err != nil {
			http.Error(w, "chưa sẵn sàng", http.StatusServiceUnavailable)
			return
		}
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte("ok"))
	})
	mux.Handle(verifyPath, verify)
	for _, register := range extra {
		register(mux)
	}
	return mux
}
