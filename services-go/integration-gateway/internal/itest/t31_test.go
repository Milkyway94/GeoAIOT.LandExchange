//go:build integration

package itest

// Task T3.1: bốn đầu nối đối tác chạy với giả lập thật dựng từ infra/mocks (payment-gateway, treasury, tax, notary),
// webhook đối tác ghi biên nhận và nhật ký gọi chiều vào trên PostgreSQL thật, và truy vấn /admin/integrations* của
// tầng lưu trữ (version, cửa sổ ghi tạm hai người, con trỏ, kết xuất).

import (
	"context"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/monitor"
	"gddd-cantho/services-go/integration-gateway/internal/notary"
	"gddd-cantho/services-go/integration-gateway/internal/payment"
	"gddd-cantho/services-go/integration-gateway/internal/signature"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
	"gddd-cantho/services-go/integration-gateway/internal/treasury"
	"gddd-cantho/services-go/integration-gateway/internal/webhook"
)

const (
	t31Token   = "ma-gia-lap-t31"
	t31ReqKey  = "khoa-yeu-cau-t31-kiem-thu"
	t31HookKey = "khoa-webhook-t31-kiem-thu"
	officerX   = "0193b8a4-7c1e-7d2a-9f3b-0000000031a1"
	officerY   = "0193b8a4-7c1e-7d2a-9f3b-0000000031a2"
)

// startGoMock dựng một giả lập Go từ infra/mocks/<dir> rồi chạy trên cổng tự do.
func startGoMock(t *testing.T, dir, prefix string, env ...string) string {
	t.Helper()
	tmp := t.TempDir()
	bin := filepath.Join(tmp, dir+"-mock")
	build := exec.Command("go", "build", "-o", bin, ".")
	build.Dir = filepath.Join(repoRoot, "infra", "mocks", dir)
	build.Env = append(os.Environ(), "GOTOOLCHAIN=local", "GOWORK=off")
	if out, err := build.CombinedOutput(); err != nil {
		t.Fatalf("dựng giả lập %s: %v\n%s", dir, err, out)
	}
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	addr := l.Addr().String()
	_ = l.Close()
	cmd := exec.Command(bin)
	cmd.Env = append(os.Environ(), append([]string{prefix + "ADDR=" + addr, prefix + "TOKEN=" + t31Token,
		prefix + "TIMEOUT_DELAY=1s", prefix + "SLOW_DELAY=10ms", prefix + "FLAKY_FAIL_COUNT=2"}, env...)...)
	cmd.Stdout, cmd.Stderr = io.Discard, io.Discard
	if err := cmd.Start(); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = cmd.Process.Kill(); _ = cmd.Wait() })
	url := "http://" + addr
	for deadline := time.Now().Add(20 * time.Second); time.Now().Before(deadline); time.Sleep(100 * time.Millisecond) {
		if resp, err := http.Get(url + "/healthz"); err == nil {
			_ = resp.Body.Close()
			if resp.StatusCode == http.StatusOK {
				return url
			}
		}
	}
	t.Fatalf("giả lập %s không sẵn sàng", dir)
	return ""
}

func resetT31(t *testing.T) {
	t.Helper()
	reset(t)
	if _, err := adminPool.Exec(context.Background(), `TRUNCATE land_parcel.integration_verbose_window;
		UPDATE land_parcel.integration_endpoint SET status = 'not_connected', circuit_state = 'closed', avg_latency_ms = NULL
		WHERE code IN ('payment_gateway', 'treasury', 'tax', 'notary')`); err != nil {
		t.Fatal(err)
	}
}

func partnerClient(t *testing.T, st *store.Store, code, url, reqKey string) *connector.Client {
	t.Helper()
	mon := monitor.New(code, st, st, time.Second, "not_connected", ilis.CircuitClosed, discard(), nil)
	c, err := connector.New(connector.Options{Endpoint: code, BaseURL: url, BearerToken: t31Token, RequestSecret: []byte(reqKey),
		Timeout: 500 * time.Millisecond, RatePerSec: 100, RateBurst: 100,
		Policy:  ilis.Policy{TransportBackoff: []time.Duration{10 * time.Millisecond, 10 * time.Millisecond}},
		Breaker: ilis.NewBreaker(10, time.Minute, nil, mon.OnCircuitChange), Observer: mon})
	if err != nil {
		t.Fatal(err)
	}
	return c
}

func setScenario(t *testing.T, url, sc string) {
	t.Helper()
	req, _ := http.NewRequest(http.MethodPut, url+"/mock/scenario", strings.NewReader(`{"scenario":"`+sc+`"}`))
	resp, err := http.DefaultClient.Do(req)
	if err != nil || resp.StatusCode != 200 {
		t.Fatalf("đặt kịch bản %s: %v", sc, err)
	}
	_ = resp.Body.Close()
}

func openStore(t *testing.T) *store.Store {
	t.Helper()
	st, err := store.Open(context.Background(), svcURL)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(st.Close)
	return st
}

// partnerServer phục vụ ba webhook đối tác trên store thật.
func partnerServer(t *testing.T, st *store.Store) *httptest.Server {
	t.Helper()
	v := signature.Verifier{Secrets: [][]byte{[]byte(t31HookKey)}, Tolerance: 5 * time.Minute}
	h := &webhook.PartnerHandler{Receipts: st, Audit: st, Logger: discard(), Partners: []webhook.Partner{
		{Endpoint: "payment_gateway", Path: "/api/v1/webhooks/payment-gateway", Label: "Cổng thanh toán", Verifier: v,
			Parse: webhook.ParsePayment, Respond: webhook.RespondPayment},
		{Endpoint: "treasury", Path: "/api/v1/webhooks/treasury", Label: "Kho bạc", Verifier: v,
			Parse: webhook.ParseTreasury, Respond: webhook.RespondReceipt},
		{Endpoint: "notary", Path: "/api/v1/webhooks/notary", Label: "công chứng", Verifier: v,
			Parse: webhook.ParseNotary, Respond: webhook.RespondReceipt},
	}}
	mux := http.NewServeMux()
	h.Register(mux)
	srv := httptest.NewServer(mux)
	t.Cleanup(srv.Close)
	return srv
}

func count(t *testing.T, sql string, args ...any) int {
	t.Helper()
	var n int
	if err := adminPool.QueryRow(context.Background(), sql, args...).Scan(&n); err != nil {
		t.Fatal(err)
	}
	return n
}

func mockPost(t *testing.T, url, body string, hdr map[string]string) {
	t.Helper()
	req, _ := http.NewRequest(http.MethodPost, url, strings.NewReader(body))
	req.Header.Set("Content-Type", "application/json")
	for k, v := range hdr {
		req.Header.Set(k, v)
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	b, _ := io.ReadAll(resp.Body)
	_ = resp.Body.Close()
	if resp.StatusCode >= 300 {
		t.Fatalf("%s: %d %s", url, resp.StatusCode, b)
	}
}

func TestT31PaymentGatewayEndToEnd(t *testing.T) {
	resetT31(t)
	ctx := context.Background()
	st := openStore(t)
	srv := partnerServer(t, st)
	url := startGoMock(t, "payment-gateway", "PAYMENT_MOCK_", "PAYMENT_MOCK_REQUEST_SECRET="+t31ReqKey,
		"PAYMENT_MOCK_WEBHOOK_SECRET="+t31HookKey, "PAYMENT_MOCK_WEBHOOK_URL="+srv.URL+"/api/v1/webhooks/payment-gateway")
	pc := payment.New(partnerClient(t, st, payment.EndpointCode, url, t31ReqKey))
	in := payment.CreateRequest{OrderCode: "OC-T31-1", AmountVND: 150_000_000, TransferMemo: "GDDD CT-T31 NOP COC",
		ExpiresAt: time.Now().Add(time.Hour)}
	p, err := pc.Create(ctx, in)
	if err != nil || p.Status != payment.StatusPending {
		t.Fatalf("tạo yêu cầu: %v", err)
	}
	if again, err := pc.Create(ctx, in); err != nil || again.ID != p.ID {
		t.Fatalf("tạo lại phải trả yêu cầu cũ (idempotent): %v", err)
	}
	other := in
	other.AmountVND++
	if _, err := pc.Create(ctx, other); err == nil {
		t.Fatal("cùng order_code khác số tiền phải bị từ chối")
	} else if be, ok := connector.AsBusiness(err); !ok || be.Code != "conflicting_request" {
		t.Fatalf("muốn BusinessError: %v", err)
	}

	// Lệch số tiền phía cổng là lỗi lược đồ, không tin số tiền đối tác tự đổi.
	setScenario(t, url, "amount_mismatch")
	in2 := in
	in2.OrderCode = "OC-T31-2"
	if _, err := pc.Create(ctx, in2); connector.ClassOf(err) != ilis.ClassContract {
		t.Fatalf("lệch số tiền phải là contract: %v", err)
	}
	setScenario(t, url, "flaky")
	if _, err := pc.Get(ctx, p.ID); err != nil {
		t.Fatalf("flaky phải thành công sau thử lại: %v", err)
	}
	setScenario(t, url, "normal")

	// Hoàn tất thanh toán, giả lập gửi webhook trùng hai lần: một biên nhận.
	mockPost(t, url+"/mock/payment-requests/"+p.ID+"/complete", `{"status":"succeeded"}`,
		map[string]string{"X-Mock-Scenario": "webhook_duplicate"})
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_webhook_receipt WHERE endpoint_code = 'payment_gateway'`); n != 1 {
		t.Fatalf("biên nhận: %d", n)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE endpoint_code = 'payment_gateway'
		AND direction = 'inbound' AND result_code IN ('ok', 'duplicate')`); n != 2 {
		t.Fatalf("nhật ký gọi chiều vào: %d", n)
	}
	// Webhook sai chữ ký: 401, kiểm toán, không biên nhận.
	p2, err := pc.Create(ctx, payment.CreateRequest{OrderCode: "OC-T31-3", AmountVND: 1000, TransferMemo: "GDDD X",
		ExpiresAt: time.Now().Add(time.Hour)})
	if err != nil {
		t.Fatal(err)
	}
	mockPost(t, url+"/mock/payment-requests/"+p2.ID+"/complete", `{"status":"failed"}`,
		map[string]string{"X-Mock-Scenario": "webhook_bad_signature"})
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_webhook_receipt WHERE endpoint_code = 'payment_gateway'`); n != 1 {
		t.Fatal("webhook sai chữ ký không được ghi biên nhận")
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE payload::text LIKE '%webhook.signature_invalid%'`); n != 1 {
		t.Fatalf("kiểm toán chữ ký sai: %d", n)
	}
	// Nhật ký chiều ra: mọi lần gọi (kể cả thử lại) có dòng, không có nội dung thông điệp, đường dẫn theo mẫu.
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE endpoint_code = 'payment_gateway'
		AND direction = 'outbound' AND payload_capture = 'none' AND payload_ref IS NULL`); n < 7 {
		t.Fatalf("nhật ký chiều ra: %d", n)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE request_path_masked LIKE '%PG-GL-%'`); n != 0 {
		t.Fatal("đường dẫn phải theo mẫu, không chứa mã")
	}
	// T3.1b: biên nhận phát payment.gateway_result_received cùng giao dịch rồi đặt processed_at.
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_webhook_receipt WHERE processed_at IS NULL`); n != 0 {
		t.Fatal("biên nhận đã phát sự kiện phải có processed_at")
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'payment.gateway_result_received'`); n != 1 {
		t.Fatalf("đúng một payment.gateway_result_received: %d", n)
	}
}

func TestT31TreasuryTaxNotary(t *testing.T) {
	resetT31(t)
	ctx := context.Background()
	st := openStore(t)
	srv := partnerServer(t, st)

	turl := startGoMock(t, "treasury", "TREASURY_MOCK_", "TREASURY_MOCK_WEBHOOK_SECRET="+t31HookKey,
		"TREASURY_MOCK_WEBHOOK_URL="+srv.URL+"/api/v1/webhooks/treasury")
	tc := treasury.New(partnerClient(t, st, treasury.EndpointCode, turl, ""))
	acc, err := tc.OpenHoldingAccount(ctx, "CT-T31-1", 200_000_000, "MO-T31-1")
	if err != nil || acc.Status != treasury.AccountOpen {
		t.Fatalf("mở tài khoản: %v", err)
	}
	mockPost(t, turl+"/mock/deposits", fmt.Sprintf(`{"account_no":%q,"amount_vnd":200000000}`, acc.AccountNo),
		map[string]string{"X-Mock-Scenario": "webhook_duplicate"})
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_webhook_receipt WHERE endpoint_code = 'treasury'`); n != 1 {
		t.Fatalf("biên nhận Kho bạc: %d", n)
	}
	items, err := tc.Statement(ctx, time.Now().AddDate(0, 0, -1), time.Now().AddDate(0, 0, 1))
	if err != nil || len(items) != 1 || items[0].AmountVND != 200_000_000 {
		t.Fatalf("sao kê: %v %+v", err, items)
	}
	d, err := tc.RequestDisbursement(ctx, treasury.DisbursementRequest{RequestRef: "DN-T31-1", AccountNo: acc.AccountNo,
		Kind: treasury.KindRelease, AmountVND: 200_000_000, BeneficiaryRef: "B-GL-1", LegalBasis: "Hợp đồng đã công chứng (giả lập)"})
	if err != nil || d.Status != treasury.DisbursementExecuted {
		t.Fatalf("đề nghị chi: %v %+v", err, d)
	}

	xurl := startGoMock(t, "tax", "TAX_MOCK_", "TAX_MOCK_REQUEST_SECRET="+t31ReqKey, "TAX_MOCK_PROCESSING_DELAY=0s")
	xc := tax.New(partnerClient(t, st, tax.EndpointCode, xurl, t31ReqKey))
	decl, err := xc.SubmitDeclaration(ctx, tax.DeclarationRequest{DeclarationRef: "TK-T31-1", CaseCode: "CT-T31-1",
		CaseType: "transfer", ParcelRef: "GL-1", DeclaredPriceVND: 1_000_000_000, ReferencePriceVND: 800_000_000,
		Parties: []tax.PartyRef{{Role: "transferor", Ref: "P-GL-1"}, {Role: "transferee", Ref: "P-GL-2"}}})
	if err != nil || decl.Status != tax.StatusDetermined || decl.Notice == nil {
		t.Fatalf("tờ khai: %v %+v", err, decl)
	}
	conf := tax.ConfirmRequest{ConfirmationRef: "XN-T31-1", AmountVND: decl.Notice.TotalVND, TreasuryRef: "KB-GL-1", PaidAt: time.Now()}
	if _, err := xc.ConfirmPayment(ctx, decl.Notice.TaxNoticeNo, conf); err != nil {
		t.Fatalf("xác nhận đã nộp: %v", err)
	}
	conf.ConfirmationRef, conf.AmountVND = "XN-T31-2", conf.AmountVND-1
	if _, err := xc.ConfirmPayment(ctx, decl.Notice.TaxNoticeNo, conf); err == nil {
		t.Fatal("lệch số tiền phải bị từ chối")
	} else if be, ok := connector.AsBusiness(err); !ok || be.Code != "amount_mismatch" {
		t.Fatalf("muốn amount_mismatch: %v", err)
	}

	nurl := startGoMock(t, "notary", "NOTARY_MOCK_", "NOTARY_MOCK_REQUEST_SECRET="+t31ReqKey,
		"NOTARY_MOCK_WEBHOOK_SECRET="+t31HookKey, "NOTARY_MOCK_WEBHOOK_URL="+srv.URL+"/api/v1/webhooks/notary")
	nc := notary.New(partnerClient(t, st, notary.EndpointCode, nurl, t31ReqKey))
	dos, err := nc.SubmitDossier(ctx, notary.DossierRequest{DossierRef: "HS-T31-1", CaseCode: "CT-T31-1", CaseType: "transfer",
		ParcelRef: "GL-1", PriceVND: 1_000_000_000,
		Article55:          notary.Article55Result{Clause1: "pass", Clause2: "pass", Clause3: "manual_check", Clause4: "pass", NotRestricted: "pass"},
		RestrictionRecheck: notary.RecheckClear, RestrictionCheckAt: time.Now(), PartyRefs: []string{"P-GL-1", "P-GL-2"}})
	if err != nil {
		t.Fatalf("chuyển công chứng: %v", err)
	}
	mockPost(t, nurl+"/mock/dossiers/"+dos.ID+"/decide", `{"outcome":"notarized"}`, nil)
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_webhook_receipt WHERE endpoint_code = 'notary'`); n != 1 {
		t.Fatalf("biên nhận công chứng: %d", n)
	}
	for _, code := range []string{"treasury", "tax", "notary"} {
		if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE endpoint_code = $1 AND direction = 'outbound'`, code); n == 0 {
			t.Fatalf("thiếu nhật ký gọi %s", code)
		}
	}
}

func TestT31AdminStore(t *testing.T) {
	resetT31(t)
	ctx := context.Background()
	st := openStore(t)
	sc := store.Scope{OfficerID: officerX, RoleCodes: []string{"system_admin"}, CityWide: true}
	now := time.Now()

	eps, meta, err := st.ListEndpoints(ctx, sc, now)
	if err != nil || len(eps) != 8 || meta.TotalConnectors != 8 {
		t.Fatalf("tám đầu nối: %v %d", err, len(eps))
	}
	ep, err := st.GetEndpoint(ctx, sc, "treasury")
	if err != nil {
		t.Fatal(err)
	}
	noAudit := func(_, _ store.Endpoint) ([]events.Outbox, error) { return nil, nil }
	ms := 1500
	if _, err := st.PatchEndpoint(ctx, sc, "treasury", ep.Version+1, store.EndpointPatch{LatencyWarningMs: &ms}, noAudit); apperr.CodeOf(err) != apperr.ConflictStaleVersion {
		t.Fatalf("version cũ: %v", err)
	}
	after, err := st.PatchEndpoint(ctx, sc, "treasury", ep.Version, store.EndpointPatch{LatencyWarningMs: &ms}, noAudit)
	if err != nil || after.LatencyWarningMs != 1500 || after.Version != ep.Version+1 || *after.SyncScheduleCron != "0 6,18 * * *" {
		t.Fatalf("sửa: %v %+v", err, after)
	}
	t.Cleanup(func() {
		_, _ = adminPool.Exec(context.Background(), `UPDATE land_parcel.integration_endpoint SET latency_warning_ms = 1000 WHERE code = 'treasury'`)
	})
	if _, err := st.GetEndpoint(ctx, sc, "khong-co"); apperr.CodeOf(err) != apperr.NotFound {
		t.Fatal("không có đầu nối")
	}

	// Cửa sổ ghi tạm: hai người, một cửa sổ mở mỗi đầu nối, tắt trước hạn, tự đóng khi hết hạn.
	audit := func(store.VerboseWindow) ([]events.Outbox, error) { return nil, nil }
	w := store.VerboseWindow{EndpointCode: "payment_gateway", EnabledByOfficerID: officerX, ApprovedByOfficerID: officerY,
		Reason: "Gỡ lỗi chữ ký webhook", DurationMinutes: 30}
	if _, err := st.OpenVerboseWindow(ctx, sc, w, now, audit); err != nil {
		t.Fatal(err)
	}
	if _, err := st.OpenVerboseWindow(ctx, sc, w, now, audit); apperr.CodeOf(err) != apperr.ConflictDuplicate {
		t.Fatalf("đang mở: %v", err)
	}
	self := w
	self.EndpointCode, self.ApprovedByOfficerID = "tax", officerX
	if _, err := st.OpenVerboseWindow(ctx, sc, self, now, audit); err == nil {
		t.Fatal("CSDL phải chặn người duyệt trùng người bật (chk_ivw_two_person)")
	}
	closed, err := st.CloseVerboseWindow(ctx, sc, "payment_gateway", officerX, now.Add(time.Minute), audit)
	if err != nil || closed.DisabledAt == nil {
		t.Fatalf("tắt: %v", err)
	}
	if _, err := st.CloseVerboseWindow(ctx, sc, "payment_gateway", officerX, now, audit); apperr.CodeOf(err) != apperr.NotFound {
		t.Fatal("không có cửa sổ mở")
	}
	short := w
	short.DurationMinutes = 1
	if _, err := st.OpenVerboseWindow(ctx, sc, short, now, audit); err != nil {
		t.Fatal(err)
	}
	if _, err := st.OpenVerboseWindow(ctx, sc, short, now.Add(2*time.Minute), audit); err != nil {
		t.Fatalf("cửa sổ đã hết hạn phải tự đóng: %v", err)
	}

	// Nhật ký gọi: con trỏ keyset và kết xuất có ngưỡng.
	for i := 0; i < 3; i++ {
		if err := st.RecordInbound(ctx, store.InboundCall{Endpoint: "notary", Operation: "webhook", PathMasked: "/api/v1/webhooks/notary",
			HTTPStatus: 201, ResultCode: "ok", TraceID: fmt.Sprintf("t31-%d", i), At: now.Add(time.Duration(i) * time.Second)}); err != nil {
			t.Fatal(err)
		}
	}
	f := store.CallFilter{EndpointCode: "notary"}
	page1, more, err := st.ListCalls(ctx, sc, f, nil, 2)
	if err != nil || len(page1) != 2 || !more || page1[0].TraceID != "t31-2" || page1[0].Direction != "inbound" {
		t.Fatalf("trang 1: %v %+v", err, page1)
	}
	last := page1[1]
	page2, more, err := st.ListCalls(ctx, sc, f, &store.CallCursor{OccurredAt: last.OccurredAt, ID: last.ID}, 2)
	if err != nil || len(page2) != 1 || more || page2[0].TraceID != "t31-0" {
		t.Fatalf("trang 2: %v %+v", err, page2)
	}
	if c, err := st.GetCall(ctx, sc, page2[0].ID); err != nil || c.MessageBodyRecorded {
		t.Fatal(err)
	}
	if _, _, err := st.ExportCalls(ctx, sc, f, 2, func(int) ([]events.Outbox, error) { return nil, nil }); apperr.CodeOf(err) != apperr.ExportApprovalRequired {
		t.Fatalf("vượt ngưỡng: %v", err)
	}
	rows, total, err := st.ExportCalls(ctx, sc, f, 500, func(int) ([]events.Outbox, error) { return nil, nil })
	if err != nil || len(rows) != 3 || total != 3 {
		t.Fatalf("kết xuất: %v %d", err, total)
	}
}
