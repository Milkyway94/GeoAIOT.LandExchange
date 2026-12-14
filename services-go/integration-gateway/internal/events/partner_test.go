package events_test

import (
	"context"
	"encoding/json"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/outbox"
)

// validate kiểm vỏ sự kiện bằng chính tệp schema hợp đồng contracts/events/schemas.
func validate(t *testing.T, file string, ev events.Outbox) {
	t.Helper()
	path, err := filepath.Abs(filepath.Join("..", "..", "..", "..", "contracts", "events", "schemas", file))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	sch, err := c.Compile(path)
	if err != nil {
		t.Fatalf("biên dịch schema %s: %v", file, err)
	}
	raw, err := json.Marshal(outbox.ToEnvelope(ev))
	if err != nil {
		t.Fatal(err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := sch.Validate(doc); err != nil {
		t.Fatalf("không khớp schema %s: %v\n%s", file, err, raw)
	}
}

func key(t *testing.T, ev events.Outbox) string {
	t.Helper()
	k, err := events.PartitionKey(ev.EventName, ev.AggregateID, ev.Payload)
	if err != nil {
		t.Fatal(err)
	}
	return k
}

var (
	ict = time.FixedZone("ICT", 7*3600)
	// Phần giây 9 chữ số: schema chỉ nhận tối đa 6.
	at = time.Date(2026, 12, 14, 10, 0, 0, 123456789, ict)
)

func ptr[T any](v T) *T { return &v }

func ctx() context.Context { return requestid.With(context.Background(), "req-t31b") }

func TestPaymentResultSchema(t *testing.T) {
	for name, p := range map[string]events.PaymentResult{
		"thành công": {OrderCode: "OC-1", ProviderTxnRef: "DVC-1", AmountVND: 100000000, Status: "succeeded", PaidAt: &at,
			Channel: ptr("internet_banking"), ReceiptNo: ptr("BL-1")},
		"hết hạn": {OrderCode: "OC-2", ProviderTxnRef: "DVC-2", AmountVND: 5, Status: "expired"},
	} {
		t.Run(name, func(t *testing.T) {
			ev, err := events.NewPaymentGatewayResultReceived(ctx(), events.NewID(), p, at)
			if err != nil {
				t.Fatal(err)
			}
			validate(t, "payment.gateway_result_received.v1.schema.json", ev)
			if key(t, ev) != p.OrderCode {
				t.Fatal("khoá phân vùng phải là order_code")
			}
		})
	}
}

func TestTreasuryEntrySchema(t *testing.T) {
	e := events.TreasuryEntry{TreasuryRef: "KB-1", AccountNo: "KBGL1", Direction: "credit", AmountVND: 5, Memo: "GDDD CT-1",
		ValueDate: "2026-12-14", OccurredAt: at}
	ev, err := events.NewTreasuryStatementEntryReceived(ctx(), events.NewID(), e, at)
	if err != nil {
		t.Fatal(err)
	}
	validate(t, "treasury.statement_entry_received.v1.schema.json", ev)
	if key(t, ev) != "KB-1" {
		t.Fatal("khoá phân vùng phải là treasury_ref")
	}
}

func TestNotaryResultSchema(t *testing.T) {
	for name, n := range map[string]events.NotaryResult{
		"đã công chứng": {CaseCode: "CT-NK-001-0001", DossierRef: "HS-1", NotaryRef: "KQ-1", Outcome: "notarized",
			ContractNo: ptr("HD-1"), NotarizedAt: &at, NotaryOffice: "VPCC giả lập", DocumentDigest: ptr(strings.Repeat("a", 64))},
		"từ chối": {CaseCode: "CT-NK-001-0002", DossierRef: "HS-2", NotaryRef: "KQ-2", Outcome: "refused",
			NotaryOffice: "VPCC giả lập", RefusalReason: ptr("Thiếu chữ ký bên nhận")},
	} {
		t.Run(name, func(t *testing.T) {
			ev, err := events.NewNotaryResultReceived(ctx(), events.NewID(), n, at)
			if err != nil {
				t.Fatal(err)
			}
			validate(t, "notary.result_received.v1.schema.json", ev)
			if key(t, ev) != n.CaseCode {
				t.Fatal("khoá phân vùng phải là case_code")
			}
		})
	}
}

func TestTaxNoticeSchema(t *testing.T) {
	due := at.Add(30 * 24 * time.Hour)
	base := events.TaxNotice{TrackingID: events.NewID(), CaseID: events.NewID(), CaseCode: "CT-NK-001-0001",
		DeclarationRef: events.NewID(), DeclarationID: "TK-1", ResultAt: at}
	det := base
	det.Outcome, det.TaxNoticeNo, det.DeterminedAt, det.DueAt, det.TotalVND = "determined", ptr("TB-1"), &at, &due, ptr(int64(2500000))
	det.Items = []events.TaxNoticeItem{{FeeType: "personal_income_tax", PayerRole: "transferor", AmountVND: 2000000,
		BudgetSubItem: "1003", RateDesc: ptr("2%")}, {FeeType: "registration_fee", PayerRole: "transferee", AmountVND: 500000,
		BudgetSubItem: "2801"}}
	rej := base
	rej.Outcome, rej.RejectReason = "rejected", ptr("Thiếu hồ sơ gốc")
	for name, n := range map[string]events.TaxNotice{"xác định": det, "từ chối": rej} {
		t.Run(name, func(t *testing.T) {
			ev, err := events.NewTaxNoticeReceived(ctx(), n)
			if err != nil {
				t.Fatal(err)
			}
			validate(t, "tax.notice_received.v1.schema.json", ev)
			if key(t, ev) != n.CaseCode {
				t.Fatal("khoá phân vùng phải là case_code")
			}
		})
	}
	bad := base
	bad.Outcome = "determined"
	if _, err := events.NewTaxNoticeReceived(ctx(), bad); err == nil {
		t.Fatal("determined thiếu thông báo phải lỗi")
	}
}

func TestSecurityAlertSchema(t *testing.T) {
	auditID := events.NewID()
	for name, a := range map[string]events.SecurityAlert{
		"hệ thống": {AlertCode: events.AlertWebhookSignatureFailed, RelatedAuditLogID: auditID,
			Details: map[string]any{"endpoint_code": "payment_gateway"}},
		"cán bộ": {AlertCode: events.AlertVerboseLoggingEnabled, RelatedAuditLogID: auditID,
			By: &events.Officer{ID: events.NewID(), Label: "Nguyễn Văn A (Quản trị hệ thống)", RoleCode: "system_admin"}},
	} {
		t.Run(name, func(t *testing.T) {
			ev, err := events.NewSecurityAlertRaised(ctx(), a, at)
			if err != nil {
				t.Fatal(err)
			}
			validate(t, "security.alert_raised.v2.schema.json", ev)
			if ev.AggregateID != auditID || key(t, ev) != a.AlertCode {
				t.Fatal("aggregate là audit_log, khoá phân vùng là alert_code")
			}
		})
	}
}
