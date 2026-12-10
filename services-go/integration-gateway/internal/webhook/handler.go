// Package webhook phục vụ HTTP của service: /healthz, /readyz và POST /api/v1/webhooks/ilis
// (contracts/openapi/integration-gateway.openapi.yaml) — đường đồng bộ theo sự kiện.
//
// CẦN CHỐT: CC-08 — iLIS có webhook không và nội dung thông báo ra sao (ADR-002 mục 3). Thông
// báo chỉ là tín hiệu: service xếp một phiên ilis_delta với trigger_kind = 'event' rồi trả lời
// ngay (QT-W3); dữ liệu thật đọc lại từ iLIS theo con trỏ đồng bộ, không tin nội dung thông báo.
package webhook

import (
	"context"
	"crypto/subtle"
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"strings"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// maxBody giới hạn thân thông báo.
const maxBody = 64 << 10

// Enqueuer xếp phiên đồng bộ.
type Enqueuer interface {
	Enqueue(ctx context.Context, jobType, trigger string) (string, error)
}

// AuditWriter ghi bản ghi kiểm toán qua hộp thư ra.
type AuditWriter interface {
	InsertOutbox(ctx context.Context, evs ...events.Outbox) error
}

// Handler là http.Handler của service.
type Handler struct {
	Token  string
	Sync   Enqueuer
	Audit  AuditWriter
	Ready  func(ctx context.Context) error
	Logger *slog.Logger
	Now    func() time.Time
}

// Routes trả mux.
func (h *Handler) Routes() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.HandleFunc("GET /readyz", h.ready)
	mux.HandleFunc("POST /api/v1/webhooks/ilis", h.ilis)
	return mux
}

func (h *Handler) ready(w http.ResponseWriter, r *http.Request) {
	if h.Ready != nil {
		if err := h.Ready(r.Context()); err != nil {
			writeJSON(w, http.StatusServiceUnavailable, map[string]string{"status": "not_ready"})
			return
		}
	}
	writeJSON(w, http.StatusOK, map[string]string{"status": "ready"})
}

func (h *Handler) now() time.Time {
	if h.Now != nil {
		return h.Now()
	}
	return time.Now()
}

func (h *Handler) ilis(w http.ResponseWriter, r *http.Request) {
	ctx := r.Context()
	reqID := requestid.From(ctx)
	// QT-W1: xác minh trước khi đọc nội dung. CẦN CHỐT: CC-08, CC-12 — mTLS hay chữ ký; tạm dùng
	// mã chia sẻ trong header Authorization: Bearer.
	got := strings.TrimPrefix(r.Header.Get("Authorization"), "Bearer ")
	if h.Token == "" || subtle.ConstantTimeCompare([]byte(got), []byte(h.Token)) != 1 {
		ev, err := events.NewAuditEntry(ctx, events.Audit{
			ActionCode: "webhook.signature_invalid", ActionLabel: "Webhook iLIS sai chữ ký hoặc mã xác thực",
			Result: "failure", IsSensitive: true,
			Details: map[string]any{"endpoint_code": "ilis", "path": "/api/v1/webhooks/ilis"},
		}, h.now())
		if err == nil {
			err = h.Audit.InsertOutbox(ctx, ev)
		}
		if err != nil {
			h.Logger.ErrorContext(ctx, "không ghi được kiểm toán webhook sai chữ ký", slog.Any("err", err))
		}
		apperr.WriteHTTP(w, apperr.New(apperr.AuthTokenInvalid), reqID)
		return
	}
	body, err := io.ReadAll(io.LimitReader(r.Body, maxBody+1))
	if err != nil || len(body) > maxBody || !isObject(body) {
		apperr.WriteHTTP(w, apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: "body", Issue: "phải là đối tượng JSON, tối đa 64 KiB"})), reqID)
		return
	}
	// Không ghi nội dung thông báo vào nhật ký: có thể chứa dữ liệu cá nhân.
	id, err := h.Sync.Enqueue(ctx, "ilis_delta", "event")
	if err != nil {
		h.Logger.ErrorContext(ctx, "không xếp được phiên đồng bộ theo sự kiện", slog.Any("err", err))
		apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), reqID)
		return
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": map[string]any{"sync_job_id": id, "status": "queued"}})
}

func isObject(b []byte) bool {
	var m map[string]json.RawMessage
	return json.Unmarshal(b, &m) == nil && m != nil
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}
