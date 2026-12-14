//go:build integration

package itest

// Task T3.1b: hợp đồng T3.C1 trên PostgreSQL thật (land_parcel V013): ON CONFLICT của QueueError khớp
// uq_sync_error_target bảy biểu thức, hàng đợi e_treasury_ref theo treasury_reconciliation_id, dòng theo dõi tờ khai
// thuế cùng tax.notice_received, webhook đối tác phát sự kiện kết quả cùng giao dịch với biên nhận, case_code và số
// liệu 24 giờ của nhật ký gọi kết nối.

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net/http"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/signature"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
	"gddd-cantho/services-go/integration-gateway/internal/taxjob"
)

func resetT31b(t *testing.T) {
	t.Helper()
	resetT31(t)
	if _, err := adminPool.Exec(context.Background(), `TRUNCATE land_parcel.tax_declaration_tracking`); err != nil {
		t.Fatal(err)
	}
}

func mismatch(id, ref string, amount int64) store.TreasuryMismatch {
	return store.TreasuryMismatch{ReconciliationID: id, TreasuryRef: ref, AmountVND: amount, Memo: "GDDD KHONG RO",
		ValueDate: "2026-12-14", ReconciliationStatus: "unmatched", AdminUnitCode: "92TA", At: time.Now()}
}

// Việc 1 (phá tương thích): sau V013, QueueError vẫn gộp lệch tái phát (ON CONFLICT khớp chỉ mục bảy biểu thức) và
// không đụng mục e_treasury_ref cùng đầu nối.
func TestT31bQueueErrorMatchesNewTargetIndex(t *testing.T) {
	resetT31b(t)
	ctx := context.Background()
	st := openStore(t)
	in := ownerInput("ILIS-GL-T31B-1", "Người giả lập B")
	first, err := st.QueueError(ctx, in)
	if err != nil {
		t.Fatalf("QueueError sau V013: %v", err)
	}
	in.At = time.Now()
	again, err := st.QueueError(ctx, in)
	if err != nil || again.ID != first.ID {
		t.Fatalf("lệch tái phát phải gộp vào dòng cũ: %v %s %s", err, first.ID, again.ID)
	}
	// Hai mục e_treasury_ref khác dòng đối soát, mọi cột đích khác giống nhau: hai dòng.
	a, err := st.QueueTreasuryRefMismatch(ctx, mismatch("0193b8a4-7c1e-7d2a-9f3b-00000031b001", "KB-T31B-1", 5))
	if err != nil || !a.Created {
		t.Fatal(err)
	}
	b, err := st.QueueTreasuryRefMismatch(ctx, mismatch("0193b8a4-7c1e-7d2a-9f3b-00000031b002", "KB-T31B-2", 5))
	if err != nil || !b.Created || a.SyncErrorID == b.SyncErrorID {
		t.Fatal(err)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE status = 'open'`); n != 3 {
		t.Fatalf("ba dòng mở: %d", n)
	}
}

func TestT31bTreasuryQueue(t *testing.T) {
	resetT31b(t)
	ctx := context.Background()
	st := openStore(t)
	const recon = "0193b8a4-7c1e-7d2a-9f3b-00000031b011"
	q, err := st.QueueTreasuryRefMismatch(ctx, mismatch(recon, "KB-T31B-11", 150_000_000))
	if err != nil || !q.Created {
		t.Fatal(err)
	}
	again, err := st.QueueTreasuryRefMismatch(ctx, mismatch(recon, "KB-T31B-11", 150_000_000))
	if err != nil || again.Created || again.SyncErrorID != q.SyncErrorID {
		t.Fatalf("gọi lại cùng nội dung: %v %+v", err, again)
	}
	if _, err := st.QueueTreasuryRefMismatch(ctx, mismatch(recon, "KB-T31B-11", 1)); !errors.Is(err, store.ErrTreasuryKeyReused) {
		t.Fatalf("cùng id khác số tiền: %v", err)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'sync.error_queued'`); n != 1 {
		t.Fatalf("sync.error_queued đúng một lần: %d", n)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE id = $1::uuid AND error_code = 'e_treasury_ref'
		AND endpoint_code = 'treasury' AND treasury_reconciliation_id = $2::uuid AND external_value->>'treasury_ref' = 'KB-T31B-11'`,
		q.SyncErrorID, recon); n != 1 {
		t.Fatal("cột treasury_reconciliation_id và external_value")
	}
	res := store.TreasuryResolution{ReconciliationID: recon, Action: "manual_assign", ResolvedBy: officerX, ResolvedAt: time.Now(),
		Note: "Gán cho hồ sơ CT-NK-001-0001", AuditLogID: "0193b8a4-7c1e-7d2a-9f3b-00000031b0a1"}
	if _, err := st.CloseTreasuryRefMismatch(ctx, store.TreasuryResolution{ReconciliationID: "0193b8a4-7c1e-7d2a-9f3b-00000031b0ff",
		Action: "no_action", ResolvedBy: officerX, ResolvedAt: time.Now(), Note: "x", AuditLogID: res.AuditLogID}); !errors.Is(err, store.ErrTreasuryQueueNotFound) {
		t.Fatalf("không có mục: %v", err)
	}
	if id, err := st.CloseTreasuryRefMismatch(ctx, res); err != nil || id != q.SyncErrorID {
		t.Fatal(err)
	}
	if id, err := st.CloseTreasuryRefMismatch(ctx, res); err != nil || id != q.SyncErrorID {
		t.Fatalf("đóng lại cùng quyết định phải idempotent: %v", err)
	}
	other := res
	other.AuditLogID = "0193b8a4-7c1e-7d2a-9f3b-00000031b0a2"
	if _, err := st.CloseTreasuryRefMismatch(ctx, other); !errors.Is(err, store.ErrTreasuryKeyReused) {
		t.Fatalf("đóng bằng quyết định khác: %v", err)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE id = $1::uuid AND status = 'resolved'
		AND resolution_action = 'manual_assign' AND resolution_audit_log_id IS NOT NULL`, q.SyncErrorID); n != 1 {
		t.Fatal("trạng thái đã đóng")
	}
}

func taxDecl(ref, status string) tax.Declaration {
	at := time.Now().UTC().Truncate(time.Second)
	d := tax.Declaration{ID: "TK-" + ref[len(ref)-4:], Ref: ref, CaseCode: "CT-NK-001-0001", Status: status, ReceivedAt: at}
	if status == tax.StatusDetermined {
		d.Notice = &tax.Notice{TaxNoticeNo: "TB-" + ref[len(ref)-4:], DeterminedAt: at, DueAt: at.Add(72 * time.Hour), TotalVND: 25_000_000,
			Items: []tax.NoticeItem{{FeeType: "personal_income_tax", PayerRole: "transferor", AmountVND: 20_000_000, BudgetSubItem: "1003"},
				{FeeType: "registration_fee", PayerRole: "transferee", AmountVND: 5_000_000, BudgetSubItem: "2801"}}}
	}
	return d
}

type memTax map[string]tax.Declaration

func (m memTax) GetDeclaration(_ context.Context, id string) (tax.Declaration, error) {
	return m[id], nil
}

func TestT31bTaxTracking(t *testing.T) {
	resetT31b(t)
	ctx := context.Background()
	st := openStore(t)
	const caseID = "0193b8a4-7c1e-7d2a-9f3b-00000031b021"
	sync := "0193b8a4-7c1e-7d2a-9f3b-00000031b022"
	pending := "0193b8a4-7c1e-7d2a-9f3b-00000031b023"

	// Kết quả đồng bộ: dòng theo dõi determined và đúng một tax.notice_received.
	d := taxDecl(sync, tax.StatusDetermined)
	tr := store.TaxTracking{DeclarationRef: sync, DeclarationID: d.ID, CaseID: caseID, CaseCode: d.CaseCode}
	if _, err := st.TrackTaxDeclaration(ctx, tr, taxjob.Result(ctx, tr, d, time.Now()), time.Now()); err != nil {
		t.Fatal(err)
	}
	if _, err := st.TrackTaxDeclaration(ctx, tr, taxjob.Result(ctx, tr, d, time.Now()), time.Now()); err != nil {
		t.Fatalf("nộp lại cùng tờ khai phải idempotent: %v", err)
	}
	other := tr
	other.CaseID = "0193b8a4-7c1e-7d2a-9f3b-00000031b0ee"
	if _, err := st.TrackTaxDeclaration(ctx, other, nil, time.Now()); !errors.Is(err, store.ErrTaxKeyReused) {
		t.Fatalf("cùng declaration_ref khác hồ sơ: %v", err)
	}

	// Kết quả bất đồng bộ: thăm dò lần đầu còn processing, lần sau determined.
	pd := taxDecl(pending, tax.StatusProcessing)
	ptr := store.TaxTracking{DeclarationRef: pending, DeclarationID: pd.ID, CaseID: caseID, CaseCode: pd.CaseCode}
	if _, err := st.TrackTaxDeclaration(ctx, ptr, taxjob.Result(ctx, ptr, pd, time.Now()), time.Now()); err != nil {
		t.Fatal(err)
	}
	m := memTax{pd.ID: pd}
	p := &taxjob.Poller{Store: st, Tax: m, Interval: time.Millisecond, BatchSize: 10, Logger: discard()}
	if n, err := p.RunOnce(ctx); err != nil || n != 0 {
		t.Fatalf("còn processing: %d %v", n, err)
	}
	m[pd.ID] = taxDecl(pending, tax.StatusDetermined)
	time.Sleep(5 * time.Millisecond)
	if n, err := p.RunOnce(ctx); err != nil || n != 1 {
		t.Fatalf("có kết quả: %d %v", n, err)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.tax_declaration_tracking WHERE status = 'determined'
		AND result_event_id IS NOT NULL AND tax_notice_no IS NOT NULL`); n != 2 {
		t.Fatalf("hai tờ khai đã xác định: %d", n)
	}
	sch := compileSchema(t, events.TaxNoticeReceived)
	envs := outboxEnvelopes(t, `event_name = 'tax.notice_received'`)
	if len(envs) != 2 {
		t.Fatalf("mỗi tờ khai đúng một tax.notice_received: %d", len(envs))
	}
	for _, raw := range envs {
		validateRaw(t, sch, raw)
	}
}

// Webhook đối tác: biên nhận, sự kiện kết quả và processed_at cùng giao dịch; đến trùng 200, lần đầu 201 (QT-W2).
func TestT31bWebhookEmitsResultEvent(t *testing.T) {
	resetT31b(t)
	st := openStore(t)
	srv := partnerServer(t, st)
	tre := `{"notification_ref":"TB-KB-T31B","account_no":"KBGL1","treasury_ref":"KB-T31B-W1","direction":"credit",
"amount_vnd":5000,"memo":"GDDD CT-NK-001-0001","value_date":"2026-12-14","occurred_at":"2026-12-14T03:00:00Z"}`
	for i, want := range []int{201, 200} {
		code := signedPost(t, srv.URL+"/api/v1/webhooks/treasury", tre)
		if code != want {
			t.Fatalf("lần %d: %d", i, code)
		}
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_webhook_receipt WHERE processed_at IS NOT NULL`); n != 1 {
		t.Fatal("biên nhận phải đặt processed_at khi đã phát sự kiện")
	}
	envs := outboxEnvelopes(t, `event_name = 'treasury.statement_entry_received'`)
	if len(envs) != 1 {
		t.Fatalf("đúng một sự kiện kết quả: %d", len(envs))
	}
	validateRaw(t, compileSchema(t, events.TreasuryStatementEntryReceived), envs[0])
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE direction = 'inbound'
		AND endpoint_code = 'treasury' AND http_status IN (200, 201)`); n != 2 {
		t.Fatalf("nhật ký chiều vào: %d", n)
	}
	// Sai chữ ký: kiểm toán và security.alert_raised.
	if code := rawPost(t, srv.URL+"/api/v1/webhooks/treasury", tre, map[string]string{"X-Signature": "sha256=sai"}); code != 401 {
		t.Fatalf("sai chữ ký: %d", code)
	}
	alerts := outboxEnvelopes(t, `event_name = 'security.alert_raised'`)
	if len(alerts) != 1 || !strings.Contains(string(alerts[0]), events.AlertWebhookSignatureFailed) {
		t.Fatalf("cảnh báo bảo mật: %d", len(alerts))
	}
	validateRaw(t, compileSchemaVersion(t, events.SecurityAlertRaised, 2), alerts[0])
}

func compileSchemaVersion(t *testing.T, eventName string, v int) *jsonschema.Schema {
	t.Helper()
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	sch, err := c.Compile(filepath.Join(repoRoot, "contracts", "events", "schemas", fmt.Sprintf("%s.v%d.schema.json", eventName, v)))
	if err != nil {
		t.Fatal(err)
	}
	return sch
}

func rawPost(t *testing.T, url, body string, hdr map[string]string) int {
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
	_, _ = io.Copy(io.Discard, resp.Body)
	_ = resp.Body.Close()
	return resp.StatusCode
}

func signedPost(t *testing.T, url, body string) int {
	t.Helper()
	h := http.Header{}
	signature.SignRequest(h, []byte(t31HookKey), time.Now(), []byte(body))
	return rawPost(t, url, body, map[string]string{signature.HeaderSignature: h.Get(signature.HeaderSignature),
		signature.HeaderTimestamp: h.Get(signature.HeaderTimestamp)})
}

// case_code trên nhật ký gọi kết nối và số liệu 24 giờ của đầu nối (QT-IL8).
func TestT31bCallLogCaseCodeAndStats(t *testing.T) {
	resetT31b(t)
	ctx := context.Background()
	st := openStore(t)
	now := time.Now()
	rec := func(caseCode string, latency time.Duration, class ilis.Class, status int) {
		t.Helper()
		if err := st.RecordCall(ctx, "tax", ilis.CallRecord{Operation: "get_declaration", Method: "GET", PathMasked: "/declarations/{id}",
			HTTPStatus: status, ResultCode: "ok", ErrorClass: string(class), Latency: latency, RecordCount: -1, CaseCode: caseCode,
			OccurredAt: now}); err != nil {
			t.Fatal(err)
		}
	}
	rec("CT-NK-001-0001", 100*time.Millisecond, "", 200)
	rec("CT-NK-001-0001", 200*time.Millisecond, ilis.ClassAuth, 401)
	rec("sai dạng", 300*time.Millisecond, ilis.ClassRateLimit, 429)
	rec("", 400*time.Millisecond, "unavailable", 503)
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE case_code = 'CT-NK-001-0001'`); n != 2 {
		t.Fatalf("case_code đúng dạng được ghi: %d", n)
	}
	if n := count(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE case_code IS NULL`); n != 2 {
		t.Fatalf("case_code sai dạng hoặc rỗng ghi null: %d", n)
	}
	sc := store.Scope{OfficerID: officerX, RoleCodes: []string{"system_admin"}, CityWide: true}
	ep, err := st.GetEndpoint(ctx, sc, "tax")
	if err != nil {
		t.Fatal(err)
	}
	if ep.Calls24h != 4 || ep.Rejected24h != 2 || ep.P95LatencyMs24h == nil || *ep.P95LatencyMs24h != 400 {
		t.Fatalf("số liệu 24 giờ: %d %d %v", ep.Calls24h, ep.Rejected24h, ep.P95LatencyMs24h)
	}
	calls, _, err := st.ListCalls(ctx, sc, store.CallFilter{EndpointCode: "tax", CaseCode: "CT-NK-001-0001"}, nil, 10)
	if err != nil || len(calls) != 2 || calls[0].CaseCode == nil || *calls[0].CaseCode != "CT-NK-001-0001" {
		t.Fatalf("lọc theo case_code: %v %d", err, len(calls))
	}
	// Ngữ cảnh lời gọi gRPC mang case_code xuống connector.
	if connector.CaseCodeFrom(connector.WithCaseCode(ctx, " CT-NK-001-0002 ")) != "CT-NK-001-0002" {
		t.Fatal("WithCaseCode")
	}
}
