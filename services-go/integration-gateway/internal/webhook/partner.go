package webhook

// Webhook của đối tác có dòng tiền hoặc hồ sơ (task T3.1): POST /api/v1/webhooks/payment-gateway, /treasury, /notary.
//
// Trình tự (docs/04 QT-W1..QT-W4, QT-F6): đọc thân thô có giới hạn → kiểm chữ ký HMAC trên thân thô TRƯỚC khi phân
// tích nội dung (sai thì 401 AUTH_TOKEN_INVALID kèm kiểm toán webhook.signature_invalid) → kiểm lược đồ → che dữ liệu
// cá nhân → ghi biên nhận idempotent theo mã giao dịch của đối tác (lần đến trùng trả thành công, không xử lý lại)
// cùng dòng nhật ký gọi kết nối chiều vào và sự kiện kết quả (payment.gateway_result_received,
// treasury.statement_entry_received, notary.result_received; docs/04 QT-W5) trong CÙNG giao dịch, đặt processed_at.
// Chữ ký sai còn phát security.alert_raised (QT-IL9). Thông báo chỉ là tín hiệu: webhook thanh toán không phải căn cứ cuối cùng,
// nguồn sự thật là đối soát Kho bạc.

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net"
	"net/http"
	"regexp"
	"slices"
	"strings"
	"time"

	"go.opentelemetry.io/otel/trace"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
	"gddd-cantho/services-go/integration-gateway/internal/signature"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// PartnerReceiver ghi biên nhận và nhật ký gọi chiều vào.
type PartnerReceiver interface {
	ReceivePartnerWebhook(ctx context.Context, in store.PartnerReceipt) (string, bool, error)
	RecordInbound(ctx context.Context, in store.InboundCall) error
}

// Parsed là thân webhook đã xác minh và kiểm lược đồ.
type Parsed struct {
	// Ref là mã tham chiếu duy nhất của đối tác (khoá idempotent, integration_webhook_receipt.webhook_ref).
	Ref string
	// CaseCode là mã hồ sơ nếu thân có (integration_call_log.case_code); rỗng khi không có.
	CaseCode string
	// Event dựng sự kiện kết quả (docs/04 QT-W5) với receipt_id là biên nhận vừa ghi; ghi cùng giao dịch với biên nhận.
	Event func(ctx context.Context, receiptID string, receivedAt time.Time) (events.Outbox, error)
}

// Partner cấu hình một đường webhook của đối tác.
type Partner struct {
	// Endpoint là integration_endpoint.code; Path là đường dẫn phục vụ.
	Endpoint string
	Path     string
	Label    string
	Verifier signature.Verifier
	// AllowedCIDRs rỗng thì không lọc theo địa chỉ nguồn. CẦN CHỐT: CC-16 — danh sách IP nguồn của đối tác.
	AllowedCIDRs []*net.IPNet
	// Parse kiểm lược đồ thân đã xác minh.
	Parse func(body []byte) (Parsed, error)
	// Respond dựng mã HTTP và thân trả lời thành công theo OpenAPI của đường này.
	Respond func(ref, receiptID string, duplicate bool) (int, any)
}

// PartnerHandler phục vụ các webhook đối tác.
type PartnerHandler struct {
	Partners []Partner
	Receipts PartnerReceiver
	Audit    AuditWriter
	Logger   *slog.Logger
	Now      func() time.Time
}

// Register gắn tuyến vào mux.
func (h *PartnerHandler) Register(mux *http.ServeMux) {
	for i := range h.Partners {
		p := h.Partners[i]
		mux.HandleFunc("POST "+p.Path, func(w http.ResponseWriter, r *http.Request) { h.serve(w, r, p) })
	}
}

func (h *PartnerHandler) now() time.Time {
	if h.Now != nil {
		return h.Now()
	}
	return time.Now()
}

func remoteAllowed(p Partner, remote string) bool {
	if len(p.AllowedCIDRs) == 0 {
		return true
	}
	host, _, err := net.SplitHostPort(remote)
	if err != nil {
		host = remote
	}
	ip := net.ParseIP(host)
	return ip != nil && slices.ContainsFunc(p.AllowedCIDRs, func(n *net.IPNet) bool { return n.Contains(ip) })
}

func (h *PartnerHandler) serve(w http.ResponseWriter, r *http.Request, p Partner) {
	start := h.now()
	ctx := r.Context()
	reqID := requestid.From(ctx)
	if reqID == "" {
		reqID = requestid.New()
		ctx = requestid.With(ctx, reqID)
	}
	call := store.InboundCall{Endpoint: p.Endpoint, Operation: "webhook", PathMasked: p.Path, TraceID: traceID(ctx),
		RequestID: reqID}
	body, readErr := io.ReadAll(io.LimitReader(r.Body, maxBody+1))
	if !remoteAllowed(p, r.RemoteAddr) || readErr != nil || len(body) > maxBody || p.Verifier.Verify(r.Header, body) != nil {
		h.rejectSignature(ctx, p, call, start)
		apperr.WriteHTTP(w, apperr.New(apperr.AuthTokenInvalid), reqID)
		return
	}
	parsed, err := p.Parse(body)
	if err != nil {
		h.recordInbound(ctx, call, http.StatusBadRequest, resultcode.SchemaError, "bad_request", start)
		apperr.WriteHTTP(w, apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: "body", Issue: err.Error()})), reqID)
		return
	}
	masked, err := MaskPayload(body)
	if err != nil {
		h.recordInbound(ctx, call, http.StatusBadRequest, resultcode.SchemaError, "bad_request", start)
		apperr.WriteHTTP(w, apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: "body", Issue: "phải là đối tượng JSON"})), reqID)
		return
	}
	newStatus, _ := p.Respond(parsed.Ref, "", false)
	dupStatus, _ := p.Respond(parsed.Ref, "", true)
	var event func(string) (events.Outbox, error)
	if parsed.Event != nil {
		event = func(receiptID string) (events.Outbox, error) { return parsed.Event(ctx, receiptID, start) }
	}
	id, dup, err := h.Receipts.ReceivePartnerWebhook(ctx, store.PartnerReceipt{Endpoint: p.Endpoint, WebhookRef: parsed.Ref,
		PayloadMasked: masked, RequestID: reqID, TraceID: call.TraceID, Operation: call.Operation, PathMasked: p.Path,
		HTTPStatus: newStatus, DuplicateHTTPStatus: dupStatus, CaseCode: parsed.CaseCode, Event: event,
		Latency: h.now().Sub(start), At: start})
	if err != nil {
		// Không ghi nội dung thông báo vào nhật ký kỹ thuật.
		h.Logger.ErrorContext(ctx, "không ghi được biên nhận webhook đối tác", slog.String("endpoint", p.Endpoint), slog.Any("err", err))
		apperr.WriteHTTP(w, apperr.New(apperr.InternalError, apperr.WithCause(err)), reqID)
		return
	}
	status, resp := p.Respond(parsed.Ref, id, dup)
	writeJSON(w, status, resp)
}

func (h *PartnerHandler) rejectSignature(ctx context.Context, p Partner, call store.InboundCall, start time.Time) {
	at := h.now()
	ev, err := events.NewAuditEntry(ctx, events.Audit{
		ActionCode: "webhook.signature_invalid", ActionLabel: "Webhook " + p.Label + " sai chữ ký",
		Result: "failure", IsSensitive: true,
		Details: map[string]any{"endpoint_code": p.Endpoint, "path": p.Path},
	}, at)
	var alert events.Outbox
	if err == nil {
		// QT-IL9, QT-F6: cảnh báo bảo mật đi kèm bản ghi kiểm toán, cùng một giao dịch ghi hộp thư ra.
		alert, err = events.NewSecurityAlertRaised(ctx, events.SecurityAlert{AlertCode: events.AlertWebhookSignatureFailed,
			RelatedAuditLogID: ev.AggregateID, Details: map[string]any{"endpoint_code": p.Endpoint, "path": p.Path}}, at)
	}
	if err == nil {
		err = h.Audit.InsertOutbox(ctx, ev, alert)
	}
	if err != nil {
		h.Logger.ErrorContext(ctx, "không ghi được kiểm toán webhook sai chữ ký", slog.String("endpoint", p.Endpoint), slog.Any("err", err))
	}
	h.recordInbound(ctx, call, http.StatusUnauthorized, resultcode.SignatureInvalid, "auth", start)
}

func (h *PartnerHandler) recordInbound(ctx context.Context, call store.InboundCall, status int, code, class string, start time.Time) {
	call.HTTPStatus, call.ResultCode, call.ErrorClass, call.At, call.Latency = status, code, class, start, h.now().Sub(start)
	if err := h.Receipts.RecordInbound(ctx, call); err != nil {
		h.Logger.ErrorContext(ctx, "không ghi được nhật ký gọi chiều vào", slog.String("endpoint", call.Endpoint), slog.Any("err", err))
	}
}

func traceID(ctx context.Context) string {
	if sc := trace.SpanContextFromContext(ctx); sc.IsValid() {
		return sc.TraceID().String()
	}
	return ""
}

// ---- Lược đồ thân của từng đối tác ----

var errSchema = errors.New("thân không đúng lược đồ")

func schemaErr(msg string) error { return errors.Join(errSchema, errors.New(msg)) }

func strictDecode(body []byte, dst any) error {
	dec := json.NewDecoder(strings.NewReader(string(body)))
	if err := dec.Decode(dst); err != nil {
		return schemaErr("phải là đối tượng JSON đúng kiểu trường (tiền là số nguyên đồng)")
	}
	return nil
}

func nonEmpty(s string) bool { return strings.TrimSpace(s) != "" && len(s) <= 256 }

// ParsePayment kiểm PaymentWebhookPayload (OpenAPI): khoá idempotent là provider_txn_ref. Sự kiện
// payment.gateway_result_received chỉ là tạm tin (QT-F8).
func ParsePayment(body []byte) (Parsed, error) {
	var p struct {
		ProviderTxnRef string     `json:"provider_txn_ref"`
		OrderCode      string     `json:"order_code"`
		AmountVND      *int64     `json:"amount_vnd"`
		Status         string     `json:"status"`
		PaidAt         *time.Time `json:"paid_at"`
		Channel        *string    `json:"channel"`
		ReceiptNo      *string    `json:"receipt_no"`
	}
	if err := strictDecode(body, &p); err != nil {
		return Parsed{}, err
	}
	if !nonEmpty(p.ProviderTxnRef) || !nonEmpty(p.OrderCode) || p.AmountVND == nil || *p.AmountVND <= 0 {
		return Parsed{}, schemaErr("cần provider_txn_ref, order_code và amount_vnd nguyên dương")
	}
	switch p.Status {
	case "succeeded":
		if p.PaidAt == nil {
			return Parsed{}, schemaErr("status succeeded cần paid_at")
		}
	case "failed", "expired":
	default:
		return Parsed{}, schemaErr("status là succeeded, failed hoặc expired")
	}
	res := events.PaymentResult{OrderCode: p.OrderCode, ProviderTxnRef: p.ProviderTxnRef, AmountVND: *p.AmountVND,
		Status: p.Status, PaidAt: p.PaidAt, Channel: p.Channel, ReceiptNo: p.ReceiptNo}
	return Parsed{Ref: p.ProviderTxnRef, Event: func(ctx context.Context, id string, at time.Time) (events.Outbox, error) {
		return events.NewPaymentGatewayResultReceived(ctx, id, res, at)
	}}, nil
}

// ParseTreasury kiểm thông báo biến động Kho bạc (TreasuryWebhookPayload, CẦN CHỐT: CC-15): khoá là notification_ref.
func ParseTreasury(body []byte) (Parsed, error) {
	var p struct {
		NotificationRef string    `json:"notification_ref"`
		AccountNo       string    `json:"account_no"`
		TreasuryRef     string    `json:"treasury_ref"`
		Direction       string    `json:"direction"`
		AmountVND       *int64    `json:"amount_vnd"`
		Memo            string    `json:"memo"`
		ValueDate       string    `json:"value_date"`
		OccurredAt      time.Time `json:"occurred_at"`
	}
	if err := strictDecode(body, &p); err != nil {
		return Parsed{}, err
	}
	if !nonEmpty(p.NotificationRef) || !nonEmpty(p.AccountNo) || !nonEmpty(p.TreasuryRef) ||
		(p.Direction != "credit" && p.Direction != "debit") || p.AmountVND == nil || *p.AmountVND <= 0 || p.OccurredAt.IsZero() {
		return Parsed{}, schemaErr("cần notification_ref, account_no, treasury_ref, direction credit|debit, amount_vnd nguyên dương, occurred_at")
	}
	if _, err := time.Parse(time.DateOnly, p.ValueDate); err != nil {
		return Parsed{}, schemaErr("value_date dạng YYYY-MM-DD")
	}
	e := events.TreasuryEntry{TreasuryRef: p.TreasuryRef, AccountNo: p.AccountNo, Direction: p.Direction, AmountVND: *p.AmountVND,
		Memo: p.Memo, ValueDate: p.ValueDate, OccurredAt: p.OccurredAt}
	return Parsed{Ref: p.NotificationRef, Event: func(ctx context.Context, id string, at time.Time) (events.Outbox, error) {
		return events.NewTreasuryStatementEntryReceived(ctx, id, e, at)
	}}, nil
}

// sha256Hex là dạng băm SHA-256 hex chữ thường (types.v1 $defs/sha256_hex).
var sha256Hex = regexp.MustCompile(`^[0-9a-f]{64}$`)

// ParseNotary kiểm kết quả công chứng (NotaryWebhookPayload, CẦN CHỐT: CC-18): khoá là notary_ref.
func ParseNotary(body []byte) (Parsed, error) {
	var p struct {
		NotaryRef     string     `json:"notary_ref"`
		DossierRef    string     `json:"dossier_ref"`
		CaseCode      string     `json:"case_code"`
		Outcome       string     `json:"outcome"`
		ContractNo    string     `json:"contract_no"`
		NotarizedAt   *time.Time `json:"notarized_at"`
		NotaryOffice  string     `json:"notary_office"`
		RefusalReason string     `json:"refusal_reason"`
		Document      *struct {
			SHA256          string `json:"sha256"`
			SignatureFormat string `json:"signature_format"`
		} `json:"document"`
	}
	if err := strictDecode(body, &p); err != nil {
		return Parsed{}, err
	}
	if !nonEmpty(p.NotaryRef) || !nonEmpty(p.DossierRef) || !nonEmpty(p.CaseCode) || !nonEmpty(p.NotaryOffice) {
		return Parsed{}, schemaErr("cần notary_ref, dossier_ref, case_code, notary_office")
	}
	r := events.NotaryResult{CaseCode: p.CaseCode, DossierRef: p.DossierRef, NotaryRef: p.NotaryRef, Outcome: p.Outcome,
		NotaryOffice: p.NotaryOffice}
	switch p.Outcome {
	case "notarized":
		if !nonEmpty(p.ContractNo) || p.NotarizedAt == nil || p.Document == nil || !sha256Hex.MatchString(p.Document.SHA256) {
			return Parsed{}, schemaErr("notarized cần contract_no, notarized_at và document.sha256 (64 ký tự hex chữ thường)")
		}
		r.ContractNo, r.NotarizedAt, r.DocumentDigest = &p.ContractNo, p.NotarizedAt, &p.Document.SHA256
	case "refused":
		if !nonEmpty(p.RefusalReason) {
			return Parsed{}, schemaErr("refused cần refusal_reason")
		}
		r.RefusalReason = &p.RefusalReason
		if p.Document != nil && sha256Hex.MatchString(p.Document.SHA256) {
			r.DocumentDigest = &p.Document.SHA256
		}
	default:
		return Parsed{}, schemaErr("outcome là notarized hoặc refused")
	}
	return Parsed{Ref: p.NotaryRef, CaseCode: p.CaseCode, Event: func(ctx context.Context, id string, at time.Time) (events.Outbox, error) {
		return events.NewNotaryResultReceived(ctx, id, r, at)
	}}, nil
}

// RespondPayment trả 200 {received: true} cho cả lần đến trùng (OpenAPI /webhooks/payment-gateway chỉ có 200).
func RespondPayment(string, string, bool) (int, any) {
	return http.StatusOK, map[string]any{"received": true}
}

// RespondReceipt trả {data: WebhookReceipt} (OpenAPI /webhooks/treasury, /webhooks/notary, docs/04 QT-W2, QT-W5): lần đầu
// 201 status received; lần đến trùng 200 status duplicate để đối tác không gửi lại.
func RespondReceipt(ref, receiptID string, dup bool) (int, any) {
	st, code := "received", http.StatusCreated
	if dup {
		st, code = "duplicate", http.StatusOK
	}
	return code, map[string]any{"data": map[string]any{"webhook_ref": ref, "receipt_id": receiptID, "status": st}}
}
