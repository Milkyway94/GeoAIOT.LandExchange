// Package webhook phục vụ HTTP của service: /healthz, /readyz, POST /api/v1/webhooks/ilis và gắn
// tuyến quản trị qua Handler.Extra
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
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// maxBody giới hạn thân thông báo.
const maxBody = 64 << 10

// Receiver ghi biên nhận webhook và xếp phiên đồng bộ trong cùng giao dịch (QT-W2, QT-W3).
type Receiver interface {
	ReceiveWebhook(ctx context.Context, in store.WebhookReceipt) (store.WebhookResult, error)
}

// AuditWriter ghi bản ghi kiểm toán qua hộp thư ra.
type AuditWriter interface {
	InsertOutbox(ctx context.Context, evs ...events.Outbox) error
}

// Handler là http.Handler của service.
type Handler struct {
	Token    string
	Receipts Receiver
	Audit    AuditWriter
	Ready    func(ctx context.Context) error
	Logger   *slog.Logger
	Now      func() time.Time
	// Extra gắn thêm tuyến vào cùng mux (tuyến quản trị của gói adminapi); nil thì bỏ qua.
	Extra func(mux *http.ServeMux)
}

// Routes trả mux.
func (h *Handler) Routes() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]string{"status": "ok"})
	})
	mux.HandleFunc("GET /readyz", h.ready)
	mux.HandleFunc("POST /api/v1/webhooks/ilis", h.ilis)
	if h.Extra != nil {
		h.Extra(mux)
	}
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
	if reqID == "" {
		// Không đi qua middleware gắn mã truy vết: sinh mã để biên nhận và nhật ký truy được.
		reqID = requestid.New()
		ctx = requestid.With(ctx, reqID)
	}
	// QT-W1: xác minh trước khi đọc nội dung. CẦN CHỐT: CC-08, CC-12 — mTLS hay chữ ký; tạm dùng
	// mã chia sẻ trong header Authorization: Bearer.
	got := strings.TrimPrefix(r.Header.Get("Authorization"), "Bearer ")
	if h.Token == "" || subtle.ConstantTimeCompare([]byte(got), []byte(h.Token)) != 1 {
		ev, err := events.NewAuditEntry(ctx, events.Audit{
			ActionCode: "webhook.signature_invalid", ActionLabel: "Webhook iLIS sai chữ ký hoặc mã xác thực",
			Result: "failure", IsSensitive: true,
			Details: map[string]any{"endpoint_code": "ilis", "path": "/api/v1/webhooks/ilis"},
		}, h.now())
		var alert events.Outbox
		if err == nil {
			// QT-IL9, QT-F6, docs/09 mục 9.5 (T3.C2): cảnh báo webhook_signature_invalid đi kèm bản ghi kiểm toán, cùng
			// giao dịch — như webhook của các đối tác khác (partner.go).
			alert, err = events.NewSecurityAlertRaised(ctx, events.SecurityAlert{AlertCode: events.AlertWebhookSignatureFailed,
				RelatedAuditLogID: ev.AggregateID, Details: map[string]any{"endpoint_code": "ilis", "path": "/api/v1/webhooks/ilis"}}, h.now())
		}
		if err == nil {
			err = h.Audit.InsertOutbox(ctx, ev, alert)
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
	ref, ok := webhookRef(body)
	if !ok {
		apperr.WriteHTTP(w, apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: refField, Issue: "bắt buộc, chuỗi không rỗng"})), reqID)
		return
	}
	masked, err := MaskPayload(body)
	if err != nil {
		apperr.WriteHTTP(w, apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: "body", Issue: "phải là đối tượng JSON"})), reqID)
		return
	}
	// Không ghi nội dung thông báo vào nhật ký kỹ thuật; biên nhận chỉ lưu bản đã che (V005).
	res, err := h.Receipts.ReceiveWebhook(ctx, store.WebhookReceipt{Endpoint: "ilis", WebhookRef: ref,
		PayloadMasked: masked, RequestID: reqID, JobType: "ilis_delta", Trigger: "event", At: h.now()})
	if err != nil {
		h.Logger.ErrorContext(ctx, "không ghi được biên nhận webhook", slog.Any("err", err))
		apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), reqID)
		return
	}
	if res.Duplicate {
		// QT-W2: lần đến trùng bị bỏ qua về mặt nghiệp vụ, trả thành công để bên gửi không thử lại.
		writeJSON(w, http.StatusOK, map[string]any{"data": map[string]any{"webhook_ref": ref, "status": "duplicate"}})
		return
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": map[string]any{"webhook_ref": ref,
		"sync_job_id": res.SyncJobID, "status": "queued"}})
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
