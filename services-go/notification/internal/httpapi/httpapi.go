// Package httpapi phục vụ HTTP của notification-service theo
// contracts/openapi/notification-service.openapi.yaml: /healthz, /readyz, bốn tuyến thông báo trong
// ứng dụng (docs/04 mục 3.19a), tám tuyến mẫu thông báo /admin/templates/** (mục 3.19) và bảy
// tuyến tin tức /admin/news/**, /news/** (mục 3.24, task T4.4).
//
// Xác thực theo mẫu services-go/integration-gateway (auth + access): kiểm token của realm, rồi tra
// người gọi ở identity-service mỗi yêu cầu — công dân qua ResolveCitizenBySubject
// (vneid_subject_id), cán bộ qua GetOfficerAccessContextByExternalId (sub, kiểm phiên theo sid).
// Mã quyền đọc từ identity-service, không từ token (docs/06 mục 5.3, AC-005).
//
// Phạm vi theo người nhận của hộp thư thực thi ở tầng truy vấn (store.ListInbox, store.MarkRead lọc
// theo mã người gọi): không có tham số nào chọn được người nhận khác.
package httpapi

import (
	"context"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"strconv"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/notification/internal/auth"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/store"
	"gddd-cantho/services-go/notification/internal/template"
)

// Inbox là phần store dùng cho hộp thư.
type Inbox interface {
	ListInbox(ctx context.Context, r store.Recipient, unreadOnly bool, limit, offset int) ([]store.InboxItem, int, error)
	MarkRead(ctx context.Context, r store.Recipient, id string) (store.InboxItem, error)
}

// TokenVerifier kiểm token của một realm.
type TokenVerifier interface {
	FromRequest(r *http.Request) (auth.Principal, error)
}

// Directory tra người gọi ở identity-service.
type Directory interface {
	OfficerBySubject(ctx context.Context, subject, sid string) (identity.Officer, error)
	CitizenBySubject(ctx context.Context, subject string) (identity.Citizen, error)
}

// OfficerNames tra họ tên, đơn vị cán bộ (identity.Client.OfficerNames) cho OfficerRef.
type OfficerNames interface {
	OfficerNames(ctx context.Context, ids []string) (map[string]identity.OfficerName, error)
}

// Handler gom phụ thuộc.
type Handler struct {
	Inbox     Inbox
	Templates Templates
	News      News
	Citizen   TokenVerifier
	Officer   TokenVerifier
	Directory Directory
	// Names dựng full_name, unit_name của OfficerRef; nil thì OfficerRef chỉ có id.
	Names OfficerNames
	// Ready kiểm các phụ thuộc cho /readyz.
	Ready func(ctx context.Context) error
	// Deployment điền biến của bản triển khai khi xem thử mẫu (như lúc gửi).
	Deployment template.Deployment
	Now        func() time.Time
	Logger     *slog.Logger
}

// Routes trả bộ định tuyến.
func (h *Handler) Routes() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(http.StatusOK) })
	mux.HandleFunc("GET /readyz", h.readyz)
	mux.HandleFunc("GET /api/v1/notifications", h.citizen(h.list))
	mux.HandleFunc("POST /api/v1/notifications/{id}/read", h.citizen(h.markRead))
	mux.HandleFunc("GET /api/v1/admin/notifications", h.officer("", h.officerInbox(h.list)))
	mux.HandleFunc("POST /api/v1/admin/notifications/{id}/read", h.officer("", h.officerInbox(h.markRead)))
	h.registerTemplates(mux)
	h.registerNews(mux)
	return mux
}

func (h *Handler) now() time.Time {
	if h.Now != nil {
		return h.Now()
	}
	return time.Now()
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
	if e, ok := apperr.As(err); ok && e.Code != apperr.InternalError {
		apperr.WriteHTTP(w, e, requestid.From(r.Context()))
		return
	}
	h.Logger.ErrorContext(r.Context(), "lỗi xử lý yêu cầu", slog.String("error", err.Error()))
	apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), requestid.From(r.Context()))
}

// tokenError trả 401 cho lỗi token.
func (h *Handler) tokenError(w http.ResponseWriter, r *http.Request, err error) {
	code := apperr.AuthTokenInvalid
	if errors.Is(err, auth.ErrMissingToken) {
		code = apperr.AuthRequired
	}
	h.Logger.InfoContext(r.Context(), "từ chối token", slog.String("reason", err.Error()))
	apperr.WriteHTTP(w, apperr.New(code), requestid.From(r.Context()))
}

// withRequestID bảo đảm yêu cầu có mã truy vết.
func withRequestID(r *http.Request) *http.Request {
	if requestid.From(r.Context()) != "" {
		return r
	}
	return r.WithContext(requestid.With(r.Context(), requestid.New()))
}

// citizen bọc tuyến công dân: token realm công dân, tra citizen.id theo vneid_subject_id.
func (h *Handler) citizen(next func(http.ResponseWriter, *http.Request, store.Recipient)) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		r = withRequestID(r)
		p, err := h.Citizen.FromRequest(r)
		if err != nil {
			h.tokenError(w, r, err)
			return
		}
		c, err := h.Directory.CitizenBySubject(r.Context(), p.Subject)
		if errors.Is(err, identity.ErrNotFound) {
			h.tokenError(w, r, err)
			return
		}
		if err != nil {
			h.fail(w, r, err)
			return
		}
		if !c.Active {
			apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), requestid.From(r.Context()))
			return
		}
		next(w, r, store.Recipient{Kind: "citizen", ID: c.ID})
	}
}

// caller là cán bộ đã qua chặng tài khoản, phiên và quyền.
type caller struct {
	principal auth.Principal
	officer   identity.Officer
}

// officer bọc tuyến cán bộ: token realm cán bộ, tra cán bộ theo sub và sid; permission rỗng thì
// chỉ đòi tài khoản đang hoạt động (hộp thư của chính mình, docs/04 mục 3.19a).
func (h *Handler) officer(permission string, next func(http.ResponseWriter, *http.Request, caller)) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		r = withRequestID(r)
		p, err := h.Officer.FromRequest(r)
		if err != nil {
			h.tokenError(w, r, err)
			return
		}
		o, err := h.Directory.OfficerBySubject(r.Context(), p.Subject, p.SessionID)
		if errors.Is(err, identity.ErrNotFound) || errors.Is(err, identity.ErrSessionInactive) {
			h.tokenError(w, r, err)
			return
		}
		if err != nil {
			h.fail(w, r, err)
			return
		}
		if !o.Active || (permission != "" && !o.Has(permission)) {
			apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), requestid.From(r.Context()))
			return
		}
		next(w, r, caller{principal: p, officer: o})
	}
}

func (h *Handler) officerInbox(next func(http.ResponseWriter, *http.Request, store.Recipient)) func(http.ResponseWriter, *http.Request, caller) {
	return func(w http.ResponseWriter, r *http.Request, c caller) {
		next(w, r, store.Recipient{Kind: "officer", ID: c.officer.ID})
	}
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

// paging đọc page, page_size theo common.yaml (page ≥ 1, page_size 1–100, mặc định 20).
func paging(r *http.Request) (page, size int, ok bool) {
	page, okP := intParam(r, "page", 1, 1, 1_000_000)
	size, okS := intParam(r, "page_size", 20, 1, 100)
	return page, size, okP && okS
}

func pageMeta(page, size, total int) map[string]any {
	return map[string]any{"page": page, "page_size": size, "total_items": total, "total_pages": (total + size - 1) / size}
}

func (h *Handler) list(w http.ResponseWriter, r *http.Request, rec store.Recipient) {
	page, size, ok := paging(r)
	unread := r.URL.Query().Get("unread_only")
	if !ok || (unread != "" && unread != "true" && unread != "false") {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithReason("page ≥ 1, page_size 1–100, unread_only true/false")))
		return
	}
	items, total, err := h.Inbox.ListInbox(r.Context(), rec, unread == "true", size, (page-1)*size)
	if err != nil {
		h.fail(w, r, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": items, "meta": pageMeta(page, size, total)})
}

func (h *Handler) markRead(w http.ResponseWriter, r *http.Request, rec store.Recipient) {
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
