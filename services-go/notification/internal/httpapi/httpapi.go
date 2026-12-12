// Package httpapi phục vụ HTTP của notification-service: /healthz, /readyz và hộp thư thông báo
// trong ứng dụng của người nhận.
//
// CẦN CHỐT: T2.4-INAPP-API — contracts/openapi/notification-service.openapi.yaml chưa có đường
// dẫn thông báo trong ứng dụng (docs/04 mục 1.9 ghi "Bỏ mẫu notifications (không có đường dẫn)").
// Bốn đường dẫn dưới đây là đề xuất của task T2.4, ghi ở "Cần sửa hợp đồng"; gateway chưa định
// tuyến tới:
//
//	GET  /api/v1/notifications                 công dân: danh sách (page, page_size, unread_only)
//	POST /api/v1/notifications/{id}/read       công dân: đánh dấu đã đọc
//	GET  /api/v1/admin/notifications           cán bộ: danh sách
//	POST /api/v1/admin/notifications/{id}/read cán bộ: đánh dấu đã đọc
//
// Phạm vi theo người nhận thực thi ở tầng truy vấn (store.ListInbox, store.MarkRead lọc theo mã
// người gọi lấy từ token): không có tham số nào chọn được người nhận khác.
package httpapi

import (
	"context"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"strconv"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/notification/internal/auth"
	"gddd-cantho/services-go/notification/internal/store"
)

// Inbox là phần store dùng cho hộp thư.
type Inbox interface {
	ListInbox(ctx context.Context, r store.Recipient, unreadOnly bool, limit, offset int) ([]store.InboxItem, int, error)
	MarkRead(ctx context.Context, r store.Recipient, id string) (store.InboxItem, error)
}

// Authenticator trả mã nội bộ người gọi từ yêu cầu.
type Authenticator interface {
	Kind() string
	FromRequest(r *http.Request) (string, error)
}

// Handler gom phụ thuộc.
type Handler struct {
	Inbox   Inbox
	Citizen Authenticator
	Officer Authenticator
	// Ready kiểm các phụ thuộc cho /readyz.
	Ready  func(ctx context.Context) error
	Logger *slog.Logger
}

// Routes trả bộ định tuyến.
func (h *Handler) Routes() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(http.StatusOK) })
	mux.HandleFunc("GET /readyz", h.readyz)
	if h.Citizen != nil {
		mux.HandleFunc("GET /api/v1/notifications", h.list(h.Citizen))
		mux.HandleFunc("POST /api/v1/notifications/{id}/read", h.markRead(h.Citizen))
	}
	if h.Officer != nil {
		mux.HandleFunc("GET /api/v1/admin/notifications", h.list(h.Officer))
		mux.HandleFunc("POST /api/v1/admin/notifications/{id}/read", h.markRead(h.Officer))
	}
	return mux
}

func (h *Handler) readyz(w http.ResponseWriter, r *http.Request) {
	if h.Ready != nil {
		if err := h.Ready(r.Context()); err != nil {
			h.Logger.WarnContext(r.Context(), "chưa sẵn sàng", slog.String("error", err.Error()))
			w.WriteHeader(http.StatusServiceUnavailable)
			return
		}
	}
	w.WriteHeader(http.StatusOK)
}

func writeJSON(w http.ResponseWriter, code int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(code)
	_ = json.NewEncoder(w).Encode(v)
}

func (h *Handler) fail(w http.ResponseWriter, r *http.Request, err error) {
	if _, ok := apperr.As(err); !ok {
		h.Logger.ErrorContext(r.Context(), "lỗi xử lý yêu cầu", slog.String("error", err.Error()))
	}
	apperr.WriteHTTP(w, err, requestid.From(r.Context()))
}

func (h *Handler) caller(w http.ResponseWriter, r *http.Request, a Authenticator) (store.Recipient, bool) {
	id, err := a.FromRequest(r)
	if err != nil {
		code := apperr.AuthTokenInvalid
		if errors.Is(err, auth.ErrMissingToken) {
			code = apperr.AuthRequired
		}
		apperr.WriteHTTP(w, apperr.New(code, apperr.WithCause(err)), requestid.From(r.Context()))
		return store.Recipient{}, false
	}
	return store.Recipient{Kind: a.Kind(), ID: id}, true
}

func intParam(r *http.Request, name string, def, lo, hi int) (int, bool) {
	s := r.URL.Query().Get(name)
	if s == "" {
		return def, true
	}
	n, err := strconv.Atoi(s)
	if err != nil || n < lo || n > hi {
		return 0, false
	}
	return n, true
}

func (h *Handler) list(a Authenticator) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		rec, ok := h.caller(w, r, a)
		if !ok {
			return
		}
		page, okP := intParam(r, "page", 1, 1, 1_000_000)
		size, okS := intParam(r, "page_size", 20, 1, 100)
		unread := r.URL.Query().Get("unread_only")
		if !okP || !okS || (unread != "" && unread != "true" && unread != "false") {
			h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithReason("page ≥ 1, page_size 1–100, unread_only true/false")))
			return
		}
		items, total, err := h.Inbox.ListInbox(r.Context(), rec, unread == "true", size, (page-1)*size)
		if err != nil {
			h.fail(w, r, err)
			return
		}
		writeJSON(w, http.StatusOK, map[string]any{"data": items, "meta": map[string]any{
			"page": page, "page_size": size, "total_items": total, "total_pages": (total + size - 1) / size,
		}})
	}
}

func (h *Handler) markRead(a Authenticator) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		rec, ok := h.caller(w, r, a)
		if !ok {
			return
		}
		id := r.PathValue("id")
		if uuid.Validate(id) != nil {
			h.fail(w, r, apperr.New(apperr.NotFound))
			return
		}
		it, err := h.Inbox.MarkRead(r.Context(), rec, id)
		if errors.Is(err, store.ErrNotFound) {
			h.fail(w, r, apperr.New(apperr.NotFound))
			return
		}
		if err != nil {
			h.fail(w, r, err)
			return
		}
		writeJSON(w, http.StatusOK, map[string]any{"data": it})
	}
}
