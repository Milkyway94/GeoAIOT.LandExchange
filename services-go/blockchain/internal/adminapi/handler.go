// Package adminapi phục vụ tuyến quản trị của blockchain-service
// (contracts/openapi/blockchain-service.openapi.yaml; task T2.3b, T2.3c):
//
//	GET  /api/v1/admin/audit-logs                                  audit.read (theo phạm vi) hoặc audit.read_own
//	GET  /api/v1/admin/audit-logs/summary                          audit.read (theo phạm vi)
//	GET  /api/v1/admin/audit-logs/{id}/proof                       audit.read (theo phạm vi) hoặc audit.read_own
//	GET  /api/v1/admin/audit-logs/security-alerts                  security.alert.read
//	POST /api/v1/admin/audit-logs/security-alerts/{id}/acknowledge security.alert.read
//	GET  /api/v1/admin/anchors                                     audit.read
//	GET  /api/v1/admin/ledger/status                               audit.read (docs/06 mục 2.5 cuối)
//
// Mỗi lần đọc audit-logs, security-alerts, proof và mỗi lần ghi nhận cảnh báo ghi một dòng audit_log
// category data_access (docs/09 mục 9.5).
//
// Chưa dựng: POST /admin/audit-logs/export. Hợp đồng đã có lược đồ, nhưng yêu cầu kết xuất được tạo ở
// reporting-service (report_export_request, luồng phê duyệt của POST /admin/exports) và chưa có kênh nào
// để blockchain-service tạo yêu cầu đó (contracts/proto không có gói reporting).
//
// Thứ tự kiểm theo docs/06 mục 7.1: (1) token realm cán bộ (401), (2) tài khoản, phiên (sid) và mã
// quyền đọc từ identity-service ở mỗi yêu cầu (401, 403), (3) phạm vi phường xã ở tầng truy vấn (dòng
// ngoài phạm vi không trả, chi tiết ngoài phạm vi là 404). Service tự kiểm, không trông vào gateway
// (AC-050). Không có tuyến nào sửa, xoá audit_log hay tắt ghi mốc (QT-AL6).
package adminapi

import (
	"context"
	"encoding/json"
	"errors"
	"log/slog"
	"net"
	"net/http"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/auth"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// TokenVerifier kiểm token realm cán bộ.
type TokenVerifier interface {
	FromRequest(r *http.Request) (auth.Principal, error)
}

// Store là phần lưu trữ tuyến quản trị dùng.
type Store interface {
	ListAudit(ctx context.Context, sc store.AuditScope, f store.AuditFilter) ([]store.AuditEntry, bool, error)
	GetAudit(ctx context.Context, sc store.AuditScope, id string) (store.AuditEntry, error)
	CountAudit(ctx context.Context, sc store.AuditScope, from, to time.Time) (store.AuditCounts, error)
	CountSecurityAlerts(ctx context.Context, sc store.AuditScope, from, to time.Time) (int64, error)
	AnchorsOfRecords(ctx context.Context, keys []store.RecordKey) ([]store.AnchorDetail, error)
	FindChain(ctx context.Context, rt ledger.RecordType, id string) (*store.ChainRow, error)
	ListAnchors(ctx context.Context, network *ledger.Network, page, size int) ([]store.AnchorDetail, int, error)
	LedgerStats(ctx context.Context) (map[ledger.Network]store.LayerStats, store.UnbatchedStats, error)
	ListSecurityAlerts(ctx context.Context, sc store.AuditScope, f store.AlertFilter) ([]store.SecurityAlert, bool, error)
	AcknowledgeAlert(ctx context.Context, sc store.AuditScope, ack store.AlertAck, log canon.AuditRow) (store.SecurityAlert, error)
	// RecordAudit ghi dòng audit_log của chính service (ở đây: ghi lần đọc nhật ký, không có bản ghi ghi mốc).
	RecordAudit(ctx context.Context, row canon.AuditRow, entry *store.ChainEntry, layers []ledger.Layer) (store.AuditOutcome, error)
}

// Handler phục vụ tuyến quản trị.
type Handler struct {
	Verifier TokenVerifier
	Access   access.Provider
	Store    Store
	Registry *ledger.Registry
	// Layers là các lớp đang ghi theo hai khoá chọn lớp (cấu hình), đúng một primary.
	Layers []ledger.Layer
	// TrustedProxies: chỉ tin X-Forwarded-For từ các dải này khi lấy IP người gọi ghi vào nhật ký lần đọc.
	TrustedProxies []*net.IPNet
	Logger         *slog.Logger
	Now            func() time.Time
}

// Register gắn các tuyến vào mux.
func (h *Handler) Register(mux *http.ServeMux) {
	mux.HandleFunc("GET /api/v1/admin/audit-logs", h.officer(h.listAudit))
	mux.HandleFunc("GET /api/v1/admin/audit-logs/summary", h.officer(h.auditSummary))
	mux.HandleFunc("GET /api/v1/admin/audit-logs/{id}/proof", h.officer(h.auditProof))
	mux.HandleFunc("GET /api/v1/admin/audit-logs/security-alerts", h.officer(h.listSecurityAlerts))
	mux.HandleFunc("POST /api/v1/admin/audit-logs/security-alerts/{id}/acknowledge", h.officer(h.acknowledgeAlert))
	mux.HandleFunc("GET /api/v1/admin/anchors", h.officer(h.listAnchors))
	mux.HandleFunc("GET /api/v1/admin/ledger/status", h.officer(h.ledgerStatus))
}

func (h *Handler) now() time.Time {
	if h.Now != nil {
		return h.Now()
	}
	return time.Now()
}

// caller là cán bộ đã qua chặng 1 và 2 (chưa kiểm mã quyền cụ thể).
type caller struct {
	principal auth.Principal
	access    access.Context
	requestID string
}

// auditScope là phạm vi đọc audit_log: audit.read theo phạm vi dữ liệu (vai trò không theo phạm vi,
// tức quản trị hệ thống, hoặc phạm vi toàn thành phố thì không lọc địa bàn), cộng audit.read_own là
// dòng do chính mình thực hiện. ok = false khi không có mã nào trong hai mã.
//
// CẦN CHỐT: T2.3b-AUDIT-SCOPE — docs/06 mục 2.4 ghi audit.read "Phạm vi" cho unit_leader và "Có"
// cho system_admin; service hiểu "Có" là không lọc địa bàn với vai trò role.requires_data_scope =
// false. Dòng không có admin_unit_code chỉ thấy được khi không lọc địa bàn (hoặc là dòng của mình).
func (c caller) auditScope(allowOwn bool) (store.AuditScope, bool) {
	var sc store.AuditScope
	read := c.access.Has(access.PermAuditRead)
	own := allowOwn && c.access.Has(access.PermAuditReadOwn)
	if !read && !own {
		return sc, false
	}
	if read {
		sc.All = c.access.IsCityWide || c.access.HasUnscopedRole
		sc.AdminUnits = c.access.AdminUnitCodes
	}
	if own && !sc.All {
		sc.OwnOfficerID = c.access.OfficerID
	}
	return sc, true
}

func (h *Handler) officer(next func(http.ResponseWriter, *http.Request, caller)) http.HandlerFunc {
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
		ac, err := h.Access.OfficerAccessBySubject(ctx, p.Subject, p.SessionID)
		if errors.Is(err, access.ErrOfficerNotFound) {
			apperr.WriteHTTP(w, apperr.New(apperr.AuthTokenInvalid), reqID)
			return
		}
		if err != nil {
			h.fail(ctx, w, reqID, "đọc ngữ cảnh phân quyền", err)
			return
		}
		if ac.SessionActive != nil && !*ac.SessionActive {
			// Phiên đã thu hồi, đăng xuất hay quá hạn (QT-SS7, KC-03).
			apperr.WriteHTTP(w, apperr.New(apperr.AuthTokenInvalid), reqID)
			return
		}
		if !ac.Active {
			apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), reqID)
			return
		}
		next(w, r, caller{principal: p, access: ac, requestID: reqID})
	}
}

// fail ghi lỗi không lường trước: nhật ký kỹ thuật chi tiết, phản hồi không lộ chuỗi kỹ thuật.
func (h *Handler) fail(ctx context.Context, w http.ResponseWriter, reqID, what string, err error) {
	if e, ok := apperr.As(err); ok && e.Code != apperr.InternalError {
		apperr.WriteHTTP(w, e, reqID)
		return
	}
	h.Logger.ErrorContext(ctx, what, slog.Any("err", err))
	apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), reqID)
}

func validation(field, issue string) error {
	return apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: field, Issue: issue}))
}

func unknownFilter(field string) error {
	return apperr.New(apperr.ValidationUnknownFilter,
		apperr.WithDetails(apperr.FieldDetail{Field: field, Issue: "tham số không được hỗ trợ"}))
}

// onlyParams trả lỗi VALIDATION_UNKNOWN_FILTER khi có tham số truy vấn ngoài danh sách.
func onlyParams(r *http.Request, allowed ...string) error {
	for k := range r.URL.Query() {
		ok := false
		for _, a := range allowed {
			ok = ok || k == a
		}
		if !ok {
			return unknownFilter(k)
		}
	}
	return nil
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

// displayZone là múi giờ hiển thị (CLAUDE.md: Asia/Ho_Chi_Minh). Thiếu tzdata thì +07:00 cố định.
var displayZone = func() *time.Location {
	if loc, err := time.LoadLocation("Asia/Ho_Chi_Minh"); err == nil {
		return loc
	}
	return time.FixedZone("ICT", 7*60*60)
}()

func ts(t time.Time) string { return t.In(displayZone).Format(time.RFC3339Nano) }

func tsPtr(t *time.Time) any {
	if t == nil {
		return nil
	}
	return ts(*t)
}
