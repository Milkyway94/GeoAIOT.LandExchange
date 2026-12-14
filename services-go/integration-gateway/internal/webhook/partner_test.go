package webhook

import (
	"context"
	"encoding/json"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/signature"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

type fakePartner struct {
	receipts []store.PartnerReceipt
	inbound  []store.InboundCall
	seen     map[string]bool
}

func (f *fakePartner) ReceivePartnerWebhook(_ context.Context, in store.PartnerReceipt) (string, bool, error) {
	f.receipts = append(f.receipts, in)
	k := in.Endpoint + "/" + in.WebhookRef
	dup := f.seen[k]
	f.seen[k] = true
	return "0193b8a4-7c1e-7d2a-9f3b-0000000000aa", dup, nil
}

func (f *fakePartner) RecordInbound(_ context.Context, in store.InboundCall) error {
	f.inbound = append(f.inbound, in)
	return nil
}

const secret = "khoa-webhook"

func partnerMux(cidrs ...*net.IPNet) (*http.ServeMux, *fakePartner, *fakeAudit) {
	f, a := &fakePartner{seen: map[string]bool{}}, &fakeAudit{}
	v := signature.Verifier{Secrets: [][]byte{[]byte(secret)}, Tolerance: 5 * time.Minute}
	h := &PartnerHandler{Receipts: f, Audit: a, Logger: slog.New(slog.NewTextHandler(io.Discard, nil)), Partners: []Partner{
		{Endpoint: "payment_gateway", Path: "/api/v1/webhooks/payment-gateway", Label: "Cổng thanh toán", Verifier: v,
			Parse: ParsePayment, Respond: RespondPayment, AllowedCIDRs: cidrs},
		{Endpoint: "treasury", Path: "/api/v1/webhooks/treasury", Label: "Kho bạc", Verifier: v, Parse: ParseTreasury, Respond: RespondReceipt},
		{Endpoint: "notary", Path: "/api/v1/webhooks/notary", Label: "công chứng", Verifier: v, Parse: ParseNotary, Respond: RespondReceipt},
	}}
	mux := http.NewServeMux()
	h.Register(mux)
	return mux, f, a
}

func post(mux http.Handler, path, body, key string) *httptest.ResponseRecorder {
	req := httptest.NewRequest(http.MethodPost, path, strings.NewReader(body))
	if key != "" {
		signature.SignRequest(req.Header, []byte(key), time.Now(), []byte(body))
	}
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, req)
	return rec
}

const paymentBody = `{"provider_txn_ref":"DVCQG-GL-1","order_code":"OC-1","amount_vnd":100000000,"status":"succeeded",
"paid_at":"2026-12-14T10:00:00+07:00","channel":"internet_banking","receipt_no":"BL-1"}`

func TestPaymentWebhookIdempotent(t *testing.T) {
	mux, f, a := partnerMux()
	for i := 0; i < 2; i++ {
		rec := post(mux, "/api/v1/webhooks/payment-gateway", paymentBody, secret)
		var out map[string]any
		_ = json.Unmarshal(rec.Body.Bytes(), &out)
		if rec.Code != 200 || out["received"] != true {
			t.Fatalf("lần %d: %d %s", i, rec.Code, rec.Body)
		}
	}
	if len(f.receipts) != 2 || f.receipts[0].WebhookRef != "DVCQG-GL-1" || f.receipts[0].HTTPStatus != 200 || len(a.evs) != 0 {
		t.Fatalf("biên nhận: %+v", f.receipts)
	}
}

func TestPartnerWebhookBadSignatureAudited(t *testing.T) {
	mux, f, a := partnerMux()
	for _, key := range []string{"", "khoa-sai"} {
		rec := post(mux, "/api/v1/webhooks/payment-gateway", paymentBody, key)
		if rec.Code != 401 {
			t.Fatalf("%q: %d", key, rec.Code)
		}
	}
	// Mỗi lần sai chữ ký: một bản ghi kiểm toán và một security.alert_raised trỏ về bản ghi đó (T3.1b).
	if len(f.receipts) != 0 || len(a.evs) != 4 || len(f.inbound) != 2 || f.inbound[0].ErrorClass != "auth" {
		t.Fatalf("kiểm toán %d, nhật ký vào %+v", len(a.evs), f.inbound)
	}
	if !strings.Contains(string(a.evs[0].Payload), "webhook.signature_invalid") {
		t.Fatal("mã hành động kiểm toán")
	}
	alert := a.evs[1]
	if alert.EventName != events.SecurityAlertRaised || alert.AggregateID != a.evs[0].AggregateID ||
		!strings.Contains(string(alert.Payload), `"alert_code":"webhook_signature_invalid"`) {
		t.Fatalf("cảnh báo bảo mật: %s %s", alert.EventName, alert.Payload)
	}
}

func TestPartnerWebhookSchemaAndMasking(t *testing.T) {
	mux, f, _ := partnerMux()
	bad := strings.Replace(paymentBody, "100000000", "1.5", 1)
	if rec := post(mux, "/api/v1/webhooks/payment-gateway", bad, secret); rec.Code != 400 {
		t.Fatalf("tiền số thực: %d", rec.Code)
	}
	if rec := post(mux, "/api/v1/webhooks/payment-gateway", strings.Replace(paymentBody, `"succeeded"`, `"paid"`, 1), secret); rec.Code != 400 {
		t.Fatal("status lạ")
	}
	tre := `{"notification_ref":"TB-KB1","account_no":"KBGL1","treasury_ref":"KB1","direction":"credit","amount_vnd":5,
"memo":"GDDD CT-1 0912345678","value_date":"2026-12-14","occurred_at":"2026-12-14T03:00:00Z"}`
	rec := post(mux, "/api/v1/webhooks/treasury", tre, secret)
	if rec.Code != 201 || !strings.Contains(rec.Body.String(), `"received"`) {
		t.Fatalf("kho bạc: %d %s", rec.Code, rec.Body)
	}
	last := f.receipts[len(f.receipts)-1]
	if strings.Contains(string(last.PayloadMasked), "0912345678") {
		t.Fatal("số điện thoại phải bị che trước khi ghi biên nhận")
	}
	if rec := post(mux, "/api/v1/webhooks/treasury", tre, secret); !strings.Contains(rec.Body.String(), "duplicate") {
		t.Fatal("trùng")
	}
	if len(f.inbound) != 2 || f.inbound[0].ResultCode != "schema_error" {
		t.Fatalf("nhật ký vào: %+v", f.inbound)
	}
}

func TestNotaryWebhook(t *testing.T) {
	mux, _, _ := partnerMux()
	ok := `{"notary_ref":"KQ-1","dossier_ref":"HS-1","case_code":"CT-1","outcome":"notarized","contract_no":"HD-1",
"notarized_at":"2026-12-14T10:00:00+07:00","notary_office":"VPCC giả lập","document":{"sha256":"` + strings.Repeat("a", 64) + `","signature_format":"PAdES"}}`
	if rec := post(mux, "/api/v1/webhooks/notary", ok, secret); rec.Code != 201 {
		t.Fatalf("%d %s", rec.Code, rec.Body)
	}
	refused := `{"notary_ref":"KQ-2","dossier_ref":"HS-2","case_code":"CT-2","outcome":"refused","notary_office":"x"}`
	if rec := post(mux, "/api/v1/webhooks/notary", refused, secret); rec.Code != 400 {
		t.Fatal("refused thiếu lý do")
	}
	if rec := post(mux, "/api/v1/webhooks/notary", strings.Replace(ok, strings.Repeat("a", 64), "abc", 1), secret); rec.Code != 400 {
		t.Fatal("sha256 sai độ dài")
	}
}

func TestAllowedCIDR(t *testing.T) {
	_, n, _ := net.ParseCIDR("10.0.0.0/8")
	mux, _, _ := partnerMux(n)
	// httptest.NewRequest đặt RemoteAddr 192.0.2.1: ngoài dải cho phép.
	if rec := post(mux, "/api/v1/webhooks/payment-gateway", paymentBody, secret); rec.Code != 401 {
		t.Fatalf("ngoài dải: %d", rec.Code)
	}
}
