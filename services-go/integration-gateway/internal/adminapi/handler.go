// Package adminapi phục vụ tuyến quản trị hàng đợi lỗi đồng bộ và phiên đồng bộ của
// integration-gateway (contracts/openapi/integration-gateway.openapi.yaml; task T2.10 theo
// QD-V1-01):
//
//	GET  /api/v1/admin/sync-errors                 parcel.sync.resolve
//	GET  /api/v1/admin/sync-errors/{id}            parcel.sync.resolve
//	POST /api/v1/admin/sync-errors/{id}/resolve    parcel.sync.resolve
//	GET  /api/v1/admin/sync-jobs                   integration.log.read (task T2.C3)
//	POST /api/v1/admin/sync-jobs                   parcel.sync.trigger, Idempotency-Key bắt buộc
//
// Thứ tự kiểm theo docs/06 mục 7.1: (1) token realm cán bộ (401), (2) mã quyền đọc từ
// identity-service ở mỗi yêu cầu (403), (3) phạm vi phường xã ở tầng truy vấn (404, không 403),
// (4) trạng thái bản ghi (409). Service tự kiểm, không trông vào gateway (AC-050).
//
// CẦN CHỐT: T2.10-READ-PERMISSION — docs/06 mục 2.2 không có mã quyền đọc riêng cho hàng đợi lỗi
// đồng bộ; xem danh sách và chi tiết dùng parcel.sync.resolve (system_admin không có mã này,
// đúng ràng buộc 9 vì bản ghi chứa tên chủ sử dụng). docs/04 mục 3.14 ghi vai trò admin cho hai
// đường GET: ghi ở mục "Cần sửa hợp đồng" của báo cáo T2.10.
//
// Chặng 1 và 2 dùng một lời gọi AccessService.GetOfficerAccessContextByExternalId với sub và sid
// của token (CC-106, QT-SS7, task T2.C2): không có cán bộ hoặc phiên (sid) không còn hiệu lực
// trả 401; tài khoản khác ACTIVE không có quyền nào nên trả 403. Token không có sid thì không
// kiểm phiên (theo hợp đồng proto).
package adminapi

import (
	"context"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"strconv"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/apperr/pgerr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/anchor"
	"gddd-cantho/services-go/integration-gateway/internal/auth"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/idempotency"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// TokenVerifier kiểm token realm cán bộ.
type TokenVerifier interface {
	FromRequest(r *http.Request) (auth.Principal, error)
}

// Store là phần lưu trữ tuyến quản trị dùng.
type Store interface {
	ListSyncErrors(ctx context.Context, sc store.Scope, f store.SyncErrorFilter, hook store.ReadHook) ([]store.SyncError, int, error)
	GetSyncError(ctx context.Context, sc store.Scope, id string, hook store.ReadHook) (store.SyncError, error)
	ResolveSyncError(ctx context.Context, sc store.Scope, id string, at time.Time, decide store.Decider, audit store.AuditBuilder) (store.SyncError, error)
	ListSyncJobs(ctx context.Context, sc store.Scope, page, pageSize int) ([]store.SyncJob, int, error)
	EnqueueManualJob(ctx context.Context, sc store.Scope, endpoint, jobType string,
		audit func(res store.ManualJobResult) ([]events.Outbox, error)) (store.ManualJobResult, error)
}

// Handler phục vụ tuyến quản trị.
type Handler struct {
	Verifier    TokenVerifier
	Access      access.Provider
	Store       Store
	Idempotency idempotency.Store
	// Anchors đọc trạng thái ghi mốc cho SyncError.anchor; nil thì anchor null (không đọc được).
	Anchors anchor.Reader
	// AnchorTimeout là hạn lời gọi Anchors; 0 thì defaultAnchorTimeout.
	AnchorTimeout time.Duration
	Logger        *slog.Logger
	Now           func() time.Time
}

// Register gắn các tuyến vào mux.
func (h *Handler) Register(mux *http.ServeMux) {
	mux.HandleFunc("GET /api/v1/admin/sync-errors", h.officer(access.PermSyncResolve, h.listSyncErrors))
	mux.HandleFunc("GET /api/v1/admin/sync-errors/{id}", h.officer(access.PermSyncResolve, h.getSyncError))
	mux.HandleFunc("POST /api/v1/admin/sync-errors/{id}/resolve", h.officer(access.PermSyncResolve, h.resolveSyncError))
	mux.HandleFunc("GET /api/v1/admin/sync-jobs", h.officer(access.PermIntegrationLogRead, h.listSyncJobs))
	mux.HandleFunc("POST /api/v1/admin/sync-jobs", h.officer(access.PermSyncTrigger, h.triggerSyncJob))
}

func (h *Handler) now() time.Time {
	if h.Now != nil {
		return h.Now()
	}
	return time.Now()
}

// caller là cán bộ đã qua chặng 1 và 2.
type caller struct {
	principal auth.Principal
	access    access.Context
	requestID string
}

func (c caller) scope() store.Scope {
	return store.Scope{OfficerID: c.access.OfficerID, RoleCodes: c.access.RoleCodes,
		AdminUnitCodes: c.access.AdminUnitCodes, CityWide: c.access.IsCityWide,
		CanViewCaseContent: c.access.CanViewCaseContent}
}

// actor là tác nhân của sự kiện kiểm toán. Nhãn lấy từ claim name/preferred_username của token.
func (c caller) actor() events.Officer {
	label := c.principal.Name
	if label == "" {
		label = "Cán bộ"
	}
	return events.Officer{ID: c.access.OfficerID, Label: label, RoleCode: c.access.PrimaryRole(),
		SessionID: c.principal.SessionID}
}

// canSeePersonalData: được đọc dữ liệu cá nhân (tên, số định danh đã che của chủ sử dụng) trong
// giá trị đối chiếu (AC-003; cùng điều kiện app_content_reader của chính sách hàng parcel_owner).
func (c caller) canSeePersonalData() bool {
	return c.access.CanViewCaseContent && c.access.AllowPersonalData
}

func (h *Handler) officer(permission string, next func(http.ResponseWriter, *http.Request, caller)) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		ctx := r.Context()
		reqID := requestid.From(ctx)
		if reqID == "" {
			reqID = requestid.New()
			r = r.WithContext(requestid.With(ctx, reqID))
			ctx = r.Context()
		}
		p, err := h.Verifier.FromRequest(r)
		if err != nil {
			code := apperr.AuthTokenInvalid
			if errors.Is(err, auth.ErrMissingToken) {
				code = apperr.AuthRequired
			}
			h.Logger.InfoContext(ctx, "từ chối token cán bộ", slog.String("reason", err.Error()))
			apperr.WriteHTTP(w, apperr.New(code), reqID)
			return
		}
		ac, err := h.Access.OfficerAccess(ctx, p.Subject, p.SessionID)
		if errors.Is(err, access.ErrOfficerNotFound) || errors.Is(err, access.ErrSessionInactive) {
			h.Logger.InfoContext(ctx, "từ chối token cán bộ", slog.String("reason", err.Error()))
			apperr.WriteHTTP(w, apperr.New(apperr.AuthTokenInvalid), reqID)
			return
		}
		if err != nil {
			h.fail(ctx, w, reqID, "đọc ngữ cảnh phân quyền", err)
			return
		}
		if !ac.Has(permission) {
			apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), reqID)
			return
		}
		next(w, r, caller{principal: p, access: ac, requestID: reqID})
	}
}

// fail ghi lỗi không lường trước: nhật ký kỹ thuật chi tiết, phản hồi không lộ chuỗi kỹ thuật. Lỗi
// PostgreSQL ánh xạ theo bảng dùng chung docs/04 mục 1.5 (libs/go/apperr/pgerr), không tự kiểm
// SQLSTATE.
func (h *Handler) fail(ctx context.Context, w http.ResponseWriter, reqID, what string, err error) {
	if e, ok := apperr.As(err); ok && e.Code != apperr.InternalError {
		apperr.WriteHTTP(w, e, reqID)
		return
	}
	if e, ok := pgerr.Translate(err); ok && e.Code != apperr.InternalError {
		h.Logger.InfoContext(ctx, what, slog.String("code", string(e.Code)), slog.Any("err", err))
		apperr.WriteHTTP(w, e, reqID)
		return
	}
	h.Logger.ErrorContext(ctx, what, slog.Any("err", err))
	apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), reqID)
}

func validation(field, issue string) error {
	return apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: field, Issue: issue}))
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

// Phân trang theo common.yaml Page, PageSize.
const (
	defaultPageSize = 20
	maxPageSize     = 100
)

func parsePage(r *http.Request) (page, size int, err error) {
	page, size = 1, defaultPageSize
	q := r.URL.Query()
	if v := q.Get("page"); v != "" {
		if page, err = strconv.Atoi(v); err != nil || page < 1 {
			return 0, 0, validation("page", "số nguyên từ 1")
		}
	}
	if v := q.Get("page_size"); v != "" {
		if size, err = strconv.Atoi(v); err != nil || size < 1 || size > maxPageSize {
			return 0, 0, validation("page_size", "số nguyên từ 1 đến 100")
		}
	}
	return page, size, nil
}

func pageMeta(page, size, total int) map[string]any {
	return map[string]any{"page": page, "page_size": size, "total_items": total,
		"total_pages": (total + size - 1) / size}
}

// displayZone là múi giờ hiển thị (CLAUDE.md: Asia/Ho_Chi_Minh). Thiếu tzdata thì +07:00 cố định.
var displayZone = func() *time.Location {
	if loc, err := time.LoadLocation("Asia/Ho_Chi_Minh"); err == nil {
		return loc
	}
	return time.FixedZone("ICT", 7*60*60)
}()

func ts(t time.Time) string { return t.In(displayZone).Format(time.RFC3339) }

func tsPtr(t *time.Time) any {
	if t == nil {
		return nil
	}
	return ts(*t)
}
