package events

// Sự kiện kết quả từ đối tác tài chính, công chứng, thuế (catalog.yaml, task T3.C1, đề xuất của tài liệu) và cảnh báo
// bảo mật security.alert_raised v2 (docs/04 QT-IL9). Bên phát integration-gateway, hộp thư ra
// integration_outbox_event; tác nhân system (actor.id null), trừ cảnh báo do cán bộ gây ra.

import (
	"context"
	"fmt"
	"time"
)

// Tên sự kiện mới của T3.C1.
const (
	PaymentGatewayResultReceived   = "payment.gateway_result_received"
	TreasuryStatementEntryReceived = "treasury.statement_entry_received"
	NotaryResultReceived           = "notary.result_received"
	TaxNoticeReceived              = "tax.notice_received"
	SecurityAlertRaised            = "security.alert_raised"
)

// securityAlertVersion là phiên bản đang dùng của security.alert_raised (catalog_version 2).
const securityAlertVersion = 2

// webhookAggregate là aggregate_type của ba sự kiện webhook (integration_webhook_receipt).
const webhookAggregate = "integration_webhook_receipt"

// eventTime là RFC 3339 tối đa 6 chữ số phần giây (types.v1 $defs/timestamp).
const eventTime = "2006-01-02T15:04:05.999999Z07:00"

func optTime(t *time.Time) any {
	if t == nil {
		return nil
	}
	return t.UTC().Format(eventTime)
}

func optStr(s *string) any {
	if s == nil || *s == "" {
		return nil
	}
	return *s
}

// PaymentResult là kết quả thanh toán cổng báo qua webhook (tạm tin, QT-F8).
type PaymentResult struct {
	OrderCode      string
	ProviderTxnRef string
	AmountVND      int64
	Status         string // succeeded, failed, expired
	PaidAt         *time.Time
	Channel        *string
	ReceiptNo      *string
}

// NewPaymentGatewayResultReceived dựng payment.gateway_result_received; aggregate_id là receipt_id.
func NewPaymentGatewayResultReceived(ctx context.Context, receiptID string, p PaymentResult, receivedAt time.Time) (Outbox, error) {
	return newOutbox(ctx, PaymentGatewayResultReceived, webhookAggregate, receiptID, receivedAt, map[string]any{
		"receipt_id": receiptID, "order_code": p.OrderCode, "provider_txn_ref": p.ProviderTxnRef, "amount_vnd": p.AmountVND,
		"gateway_status": p.Status, "paid_at": optTime(p.PaidAt), "channel": optStr(p.Channel), "receipt_no": optStr(p.ReceiptNo),
		"received_at": receivedAt.UTC().Format(eventTime),
	})
}

// TreasuryEntry là bút toán Kho bạc báo qua thông báo biến động.
type TreasuryEntry struct {
	TreasuryRef string
	AccountNo   string
	Direction   string
	AmountVND   int64
	Memo        string
	ValueDate   string // YYYY-MM-DD
	OccurredAt  time.Time
}

// NewTreasuryStatementEntryReceived dựng treasury.statement_entry_received; aggregate_id là receipt_id.
func NewTreasuryStatementEntryReceived(ctx context.Context, receiptID string, e TreasuryEntry, receivedAt time.Time) (Outbox, error) {
	return newOutbox(ctx, TreasuryStatementEntryReceived, webhookAggregate, receiptID, receivedAt, map[string]any{
		"receipt_id": receiptID, "treasury_ref": e.TreasuryRef, "account_no": e.AccountNo, "direction": e.Direction,
		"amount_vnd": e.AmountVND, "memo": e.Memo, "value_date": e.ValueDate,
		"occurred_at": e.OccurredAt.UTC().Format(eventTime), "received_at": receivedAt.UTC().Format(eventTime),
	})
}

// NotaryResult là kết quả công chứng báo qua webhook.
type NotaryResult struct {
	CaseCode       string
	DossierRef     string
	NotaryRef      string
	Outcome        string // notarized, refused
	ContractNo     *string
	NotarizedAt    *time.Time
	NotaryOffice   string
	RefusalReason  *string
	DocumentDigest *string // sha256 hex
}

// NewNotaryResultReceived dựng notary.result_received; aggregate_id là receipt_id.
func NewNotaryResultReceived(ctx context.Context, receiptID string, n NotaryResult, receivedAt time.Time) (Outbox, error) {
	return newOutbox(ctx, NotaryResultReceived, webhookAggregate, receiptID, receivedAt, map[string]any{
		"receipt_id": receiptID, "case_code": n.CaseCode, "dossier_ref": n.DossierRef, "notary_ref": n.NotaryRef,
		"outcome": n.Outcome, "contract_no": optStr(n.ContractNo), "notarized_at": optTime(n.NotarizedAt),
		"notary_office": n.NotaryOffice, "refusal_reason": optStr(n.RefusalReason), "document_digest": optStr(n.DocumentDigest),
		"received_at": receivedAt.UTC().Format(eventTime),
	})
}

// TaxNoticeItem là một khoản của thông báo nghĩa vụ tài chính.
type TaxNoticeItem struct {
	FeeType       string
	PayerRole     string
	AmountVND     int64
	BudgetSubItem string
	RateDesc      *string
	WaiveReason   *string
}

// TaxNotice là kết quả tờ khai: determined (có thông báo) hoặc rejected.
type TaxNotice struct {
	TrackingID     string
	CaseID         string
	CaseCode       string
	DeclarationRef string
	DeclarationID  string
	Outcome        string // determined, rejected
	TaxNoticeNo    *string
	DeterminedAt   *time.Time
	DueAt          *time.Time
	Items          []TaxNoticeItem
	TotalVND       *int64
	RejectReason   *string
	ResultAt       time.Time
}

// NewTaxNoticeReceived dựng tax.notice_received; aggregate_id là tracking_id. determined phải có ít nhất một khoản.
func NewTaxNoticeReceived(ctx context.Context, n TaxNotice) (Outbox, error) {
	if n.Outcome == "determined" && (len(n.Items) == 0 || n.TaxNoticeNo == nil || n.TotalVND == nil || n.DeterminedAt == nil) {
		return Outbox{}, fmt.Errorf("tax.notice_received determined thiếu số thông báo, khoản thu hoặc tổng")
	}
	if n.Outcome == "rejected" && (n.RejectReason == nil || *n.RejectReason == "") {
		return Outbox{}, fmt.Errorf("tax.notice_received rejected thiếu lý do")
	}
	items := make([]map[string]any, 0, len(n.Items))
	for _, it := range n.Items {
		items = append(items, map[string]any{"fee_type": it.FeeType, "payer_role": it.PayerRole, "amount_vnd": it.AmountVND,
			"budget_sub_item": it.BudgetSubItem, "rate_desc": optStr(it.RateDesc), "waive_reason": optStr(it.WaiveReason)})
	}
	var total any
	if n.TotalVND != nil {
		total = *n.TotalVND
	}
	return newOutbox(ctx, TaxNoticeReceived, "tax_declaration_tracking", n.TrackingID, n.ResultAt, map[string]any{
		"tracking_id": n.TrackingID, "case_id": n.CaseID, "case_code": n.CaseCode, "declaration_ref": n.DeclarationRef,
		"declaration_id": n.DeclarationID, "outcome": n.Outcome, "tax_notice_no": optStr(n.TaxNoticeNo),
		"determined_at": optTime(n.DeterminedAt), "due_at": optTime(n.DueAt), "items": items, "total_vnd": total,
		"reject_reason": optStr(n.RejectReason), "result_at": n.ResultAt.UTC().Format(eventTime),
	})
}

// Mã cảnh báo do integration-gateway phát (docs/04 QT-IL9), có trong danh mục docs/09 mục 9.5 từ task T3.C2
// (thay CẦN CHỐT: T3.1b-ALERT-CODES): verbose_logging_enabled warning, verbose_logging_disabled info (category
// config_change); webhook_signature_invalid warning (category integration). Mức và category do blockchain-service
// tra theo AlertCatalog, gateway chỉ gửi mã.
const (
	AlertVerboseLoggingEnabled  = "integration_verbose_logging_enabled"
	AlertVerboseLoggingDisabled = "integration_verbose_logging_disabled"
	AlertWebhookSignatureFailed = "webhook_signature_invalid"
)

// SecurityAlert là một cảnh báo bảo mật. RelatedAuditLogID là aggregate_id của audit.entry_recorded đi kèm (cùng
// giao dịch), cũng là aggregate_id của cảnh báo (aggregate_type audit_log).
type SecurityAlert struct {
	AlertCode         string
	RelatedAuditLogID string
	Details           map[string]any // không chứa dữ liệu cá nhân dạng rõ
	// By khác nil khi cảnh báo do cán bộ gây ra (bật, tắt ghi tạm); nil là tác nhân system.
	By *Officer
}

// NewSecurityAlertRaised dựng security.alert_raised v2. Không có IP dạng rõ: client_ip_hash null (service chưa có
// muối băm IP, CẦN CHỐT: CC-123; EV-03).
func NewSecurityAlertRaised(ctx context.Context, a SecurityAlert, at time.Time) (Outbox, error) {
	if a.AlertCode == "" || a.RelatedAuditLogID == "" {
		return Outbox{}, fmt.Errorf("security.alert_raised thiếu alert_code hoặc bản ghi kiểm toán đi kèm")
	}
	details := a.Details
	if details == nil {
		details = map[string]any{}
	}
	label := ActorLabel
	if a.By != nil {
		if a.By.ID == "" || a.By.Label == "" {
			return Outbox{}, fmt.Errorf("security.alert_raised của cán bộ thiếu mã hoặc nhãn tác nhân")
		}
		label = a.By.Label
	}
	o, err := newOutbox(ctx, SecurityAlertRaised, "audit_log", a.RelatedAuditLogID, at, map[string]any{
		"alert_code": a.AlertCode, "actor_label": label, "client_ip_hash": nil, "details": details,
	})
	if err != nil {
		return o, err
	}
	o.EventVersion = securityAlertVersion
	if a.By != nil {
		id := a.By.ID
		o.ActorKind, o.ActorID, o.ActorLabel = "officer", &id, a.By.Label
	}
	return o, nil
}
