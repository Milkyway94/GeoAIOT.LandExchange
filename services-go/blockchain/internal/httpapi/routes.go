// Package httpapi dựng bộ định tuyến HTTP của blockchain-service: /healthz (sống), /readyz (sẵn sàng:
// kết nối CSDL) và đường dẫn công khai tra cứu mã xác minh.
package httpapi

import (
	"context"
	"net/http"
	"time"
)

// readyTimeout là thời hạn kiểm sẵn sàng.
const readyTimeout = 2 * time.Second

// Routes trả bộ định tuyến.
func Routes(ready func(context.Context) error, verifyPath string, verify http.Handler) http.Handler {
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
	return mux
}
