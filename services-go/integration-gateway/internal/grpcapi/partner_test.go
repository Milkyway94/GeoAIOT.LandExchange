package grpcapi

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"testing"
	"time"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/metadata"
	"google.golang.org/protobuf/types/known/timestamppb"

	"gddd-cantho/libs/go/apperr"
	commonv1 "gddd-cantho/libs/go/gen/proto/gddd/common/v1"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/notary"
	"gddd-cantho/services-go/integration-gateway/internal/payment"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
	"gddd-cantho/services-go/integration-gateway/internal/treasury"
)

type fakePartnerEndpoints struct {
	active bool
	err    error
}

func (f fakePartnerEndpoints) Endpoint(_ context.Context, code string) (store.EndpointInfo, error) {
	return store.EndpointInfo{IsActive: f.active}, f.err
}

func base(active bool) PartnerBase {
	return PartnerBase{Endpoints: fakePartnerEndpoints{active: active}, CallTimeout: time.Second,
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Now:    func() time.Time { return time.Date(2026, 12, 14, 3, 0, 0, 0, time.UTC) }}
}

func partnerReasonOf(err error) string {
	for _, d := range apperr.ToStatus(err).Details() {
		if v, ok := d.(*errdetails.ErrorInfo); ok {
			return v.GetMetadata()[MetadataPartnerReason]
		}
	}
	return ""
}

// LOI.md mục 7: ánh xạ lỗi bộ chuyển đổi đối tác.
func TestMapPartnerErr(t *testing.T) {
	b := base(true)
	cases := []struct {
		name          string
		err           error
		code          codes.Code
		reason, class string
		partnerReason string
		retry         bool
	}{
		{"business", &connector.BusinessError{HTTPStatus: 409, Code: "insufficient_balance"}, codes.FailedPrecondition,
			"INTEGRATION_UNAVAILABLE", "business", "insufficient_balance", false},
		{"business mã lạ bị làm sạch", &connector.BusinessError{HTTPStatus: 422, Code: "Số 0912345678"}, codes.FailedPrecondition,
			"INTEGRATION_UNAVAILABLE", "business", "unspecified", false},
		{"trùng khoá", &connector.BusinessError{HTTPStatus: 409, Code: "conflicting_request"}, codes.AlreadyExists,
			"IDEMPOTENCY_KEY_REUSED", "", "", false},
		{"không có", &connector.Error{Class: ilis.ClassNotFound}, codes.NotFound, "NOT_FOUND", "", "", false},
		{"giới hạn tần suất", &connector.Error{Class: ilis.ClassRateLimit, RetryAfter: 30 * time.Second}, codes.Unavailable,
			"INTEGRATION_UNAVAILABLE", "rate_limit", "", true},
		{"hết hạn là transport", &connector.Error{Class: ilis.ClassAuth, Deadline: true}, codes.Unavailable,
			"INTEGRATION_UNAVAILABLE", "transport", "", false},
		{"sai hợp đồng", &connector.Error{Class: ilis.ClassContract}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "contract", "", false},
		{"chưa thông ngăn chặn", notary.ErrNotClear, codes.InvalidArgument, "VALIDATION_FAILED", "", "", false},
		{"lỗi kiểm dạng", errors.New("thiếu trường"), codes.InvalidArgument, "VALIDATION_FAILED", "", "", false},
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			err := b.mapPartnerErr(context.Background(), "treasury", "op", c.err)
			code, reason, class, ri := errorClassOf(t, err)
			if code != c.code || reason != c.reason || class != c.class || (ri != nil) != c.retry ||
				partnerReasonOf(err) != c.partnerReason {
				t.Fatalf("%v %s %s %v %q", code, reason, class, ri, partnerReasonOf(err))
			}
		})
	}
}

func TestBeginGates(t *testing.T) {
	_, cancel, err := base(false).begin(context.Background(), "tax", "")
	cancel()
	if code, reason, _, _ := errorClassOf(t, err); code != codes.FailedPrecondition || reason != "INTEGRATION_NOT_CONNECTED" {
		t.Fatalf("đầu nối tắt: %v %s", code, reason)
	}
	b := base(true)
	b.Endpoints = fakePartnerEndpoints{err: errors.New("db")}
	_, cancel, err = b.begin(context.Background(), "tax", "")
	cancel()
	if code, _, _, _ := errorClassOf(t, err); code != codes.Unavailable {
		t.Fatalf("lỗi CSDL: %v", code)
	}
	ctx, cancelDL := context.WithTimeout(context.Background(), time.Millisecond)
	defer cancelDL()
	b = base(true)
	b.DeadlineMargin = time.Second
	_, cancel, err = b.begin(ctx, "tax", "")
	cancel()
	if code, _, class, _ := errorClassOf(t, err); code != codes.Unavailable || class != "transport" {
		t.Fatalf("hết thời gian: %v %s", code, class)
	}
	c, cancel, err := base(true).begin(context.Background(), "tax", "CT-NK-001-0001")
	defer cancel()
	if err != nil || connector.CaseCodeFrom(c) != "CT-NK-001-0001" {
		t.Fatal("mã hồ sơ phải đi theo ngữ cảnh để ghi integration_call_log.case_code")
	}
	if _, has := c.Deadline(); !has {
		t.Fatal("phải đặt thời hạn gọi")
	}
}

type fakePayment struct {
	in      payment.CreateRequest
	caseCtx string
	err     error
}

func (f *fakePayment) Create(ctx context.Context, in payment.CreateRequest) (payment.PaymentRequest, error) {
	f.in, f.caseCtx = in, connector.CaseCodeFrom(ctx)
	return payment.PaymentRequest{ID: "PR-1", OrderCode: in.OrderCode, AmountVND: in.AmountVND, TransferMemo: in.TransferMemo,
		Status: "pending", RedirectURL: "http://mock/pay", ExpiresAt: in.ExpiresAt}, f.err
}

func (f *fakePayment) Get(context.Context, string) (payment.PaymentRequest, error) {
	return payment.PaymentRequest{ID: "PR-1"}, f.err
}

func TestCreatePaymentRequest(t *testing.T) {
	fp := &fakePayment{}
	s := &PaymentServer{PartnerBase: base(true), Payment: fp}
	req := &igv1.CreatePaymentRequestRequest{PaymentTransactionId: "0193b8a4-7c1e-7d2a-9f3b-000000000001", OrderCode: "OC-1",
		CaseCode: "CT-NK-001-0001", AmountVnd: 100, TransferMemo: "GDDD OC-1", ExpiresAt: timestamppb.Now(), ReturnUrl: ptrStr("http://x")}
	resp, err := s.CreatePaymentRequest(context.Background(), req)
	if err != nil || resp.GetPaymentRequest().GetPaymentRequestId() != "PR-1" || fp.in.ReturnURL != "http://x" ||
		fp.caseCtx != "CT-NK-001-0001" {
		t.Fatalf("%v %+v", err, fp)
	}
	bad := &igv1.CreatePaymentRequestRequest{PaymentTransactionId: "khong-phai-uuid"}
	if _, err := s.CreatePaymentRequest(context.Background(), bad); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("payment_transaction_id sai dạng")
	}
}

type fakeNotary struct{ in notary.DossierRequest }

func (f *fakeNotary) SubmitDossier(_ context.Context, in notary.DossierRequest) (notary.Dossier, error) {
	f.in = in
	return notary.Dossier{ID: "ND-1", Ref: in.DossierRef, CaseCode: in.CaseCode, Status: "received"}, nil
}

func (f *fakeNotary) GetDossier(context.Context, string) (notary.Dossier, error) {
	return notary.Dossier{}, nil
}

func notaryReq() *igv1.SubmitNotaryDossierRequest {
	return &igv1.SubmitNotaryDossierRequest{DossierRef: "HS-1", CaseCode: "CT-NK-001-0001", CaseType: commonv1.CaseType_CASE_TYPE_TRANSFER,
		ParcelRef: "P-1", PriceVnd: 1, RestrictionRecheckResult: "clear", RestrictionRecheckAt: timestamppb.Now(),
		PartyRefs: []string{"A", "B"}, Article55: &igv1.NotaryArticle55Result{Clause_1: "pass", Clause_2: "pass", Clause_3: "manual_check",
			Clause_4: "pass", NotRestricted: "pass"}}
}

func TestSubmitNotaryDossier(t *testing.T) {
	fn := &fakeNotary{}
	s := &NotaryServer{PartnerBase: base(true), Notary: fn}
	if _, err := s.SubmitNotaryDossier(context.Background(), notaryReq()); err != nil {
		t.Fatal(err)
	}
	// Điều 55 đúng bốn khoản cộng kiểm bổ sung thứ năm; manual_check gửi nguyên (T3.C2, không ánh xạ).
	if fn.in.CaseType != "transfer" || fn.in.Article55.Clause3 != "manual_check" || fn.in.Article55.NotRestricted != "pass" {
		t.Fatalf("%+v", fn.in)
	}
	r := notaryReq()
	r.RestrictionRecheckResult = "blocked"
	if _, err := s.SubmitNotaryDossier(context.Background(), r); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("chưa thông ngăn chặn phải INVALID_ARGUMENT")
	}
	r = notaryReq()
	r.Article55.Clause_4 = "unknown"
	if _, err := s.SubmitNotaryDossier(context.Background(), r); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("giá trị khoản lạ")
	}
}

type fakeTreasury struct{ TreasuryAPI }

func (fakeTreasury) Statement(context.Context, time.Time, time.Time) ([]treasury.Entry, error) {
	return nil, nil
}

type fakeTreasuryQueue struct {
	err   error
	close store.TreasuryResolution
}

func (f *fakeTreasuryQueue) QueueTreasuryRefMismatch(_ context.Context, in store.TreasuryMismatch) (store.TreasuryQueued, error) {
	return store.TreasuryQueued{SyncErrorID: "SE-1", Created: true}, f.err
}

func (f *fakeTreasuryQueue) CloseTreasuryRefMismatch(_ context.Context, in store.TreasuryResolution) (string, error) {
	f.close = in
	return "SE-1", f.err
}

func day(y, m, d int32) *commonv1.CalendarDate {
	return &commonv1.CalendarDate{Year: y, Month: m, Day: d}
}

func TestTreasuryServer(t *testing.T) {
	q := &fakeTreasuryQueue{}
	s := &TreasuryServer{PartnerBase: base(true), Treasury: fakeTreasury{}, Queue: q}
	ctx := context.Background()
	if _, err := s.ListStatementEntries(ctx, &igv1.ListStatementEntriesRequest{ValueDateFrom: day(2026, 12, 1),
		ValueDateTo: day(2026, 12, 31)}); err != nil {
		t.Fatal("31 ngày phải được", err)
	}
	if _, err := s.ListStatementEntries(ctx, &igv1.ListStatementEntriesRequest{ValueDateFrom: day(2026, 12, 1),
		ValueDateTo: day(2027, 1, 1)}); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("32 ngày phải bị từ chối")
	}
	_, err := s.OpenHoldingAccount(ctx, &igv1.OpenHoldingAccountRequest{CaseCode: "CT-1", ClientRef: "R", ExpectedAmountVnd: 1})
	if code, reason, _, _ := errorClassOf(t, err); code != codes.FailedPrecondition || reason != "INTEGRATION_NOT_CONNECTED" {
		t.Fatalf("CC-15 tắt: %v %s", code, reason)
	}
	qreq := &igv1.QueueTreasuryRefMismatchRequest{TreasuryReconciliationId: "0193B8A4-7C1E-7D2A-9F3B-000000000009",
		TreasuryRef: "KB-1", AmountVnd: 5, ValueDate: day(2026, 12, 14), ReconciliationStatus: "unmatched"}
	resp, err := s.QueueTreasuryRefMismatch(ctx, qreq)
	if err != nil || resp.GetSyncErrorId() != "SE-1" || !resp.GetCreated() {
		t.Fatal(err)
	}
	q.err = store.ErrTreasuryKeyReused
	if _, err := s.QueueTreasuryRefMismatch(ctx, qreq); apperr.ToStatus(err).Code() != codes.AlreadyExists {
		t.Fatal("cùng id khác nội dung phải ALREADY_EXISTS")
	}
	creq := &igv1.CloseTreasuryRefMismatchRequest{TreasuryReconciliationId: "0193b8a4-7c1e-7d2a-9f3b-000000000009",
		ResolutionAction: "select_admin_unit", ResolvedByOfficerId: "0193b8a4-7c1e-7d2a-9f3b-000000000002",
		ResolutionAuditLogId: "0193b8a4-7c1e-7d2a-9f3b-000000000003", ResolvedAt: timestamppb.Now(), ResolutionNote: "Đã đối chiếu"}
	if _, err := s.CloseTreasuryRefMismatch(ctx, creq); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("select_admin_unit không dùng cho e_treasury_ref")
	}
	creq.ResolutionAction = "no_action"
	q.err = store.ErrTreasuryQueueNotFound
	if _, err := s.CloseTreasuryRefMismatch(ctx, creq); apperr.ToStatus(err).Code() != codes.NotFound {
		t.Fatal("không có mục phải NOT_FOUND")
	}
	q.err = nil
	if _, err := s.CloseTreasuryRefMismatch(ctx, creq); err != nil || q.close.Action != "no_action" {
		t.Fatal(err)
	}
}

type fakeTax struct{ d tax.Declaration }

func (f fakeTax) SubmitDeclaration(context.Context, tax.DeclarationRequest) (tax.Declaration, error) {
	return f.d, nil
}
func (f fakeTax) GetDeclaration(context.Context, string) (tax.Declaration, error) { return f.d, nil }
func (f fakeTax) ConfirmPayment(context.Context, string, tax.ConfirmRequest) (tax.Confirmation, error) {
	return tax.Confirmation{}, nil
}

type fakeTracker struct {
	in  store.TaxTracking
	res *store.TaxResult
	err error
}

func (f *fakeTracker) TrackTaxDeclaration(_ context.Context, in store.TaxTracking, res *store.TaxResult, _ time.Time) (store.TaxTracking, error) {
	f.in, f.res = in, res
	return in, f.err
}

func TestSubmitTaxDeclaration(t *testing.T) {
	ref := "0193b8a4-7c1e-7d2a-9f3b-000000000010"
	caseID := "0193b8a4-7c1e-7d2a-9f3b-000000000011"
	at := time.Date(2026, 12, 14, 3, 0, 0, 0, time.UTC)
	d := tax.Declaration{ID: "TK-1", Ref: ref, CaseCode: "CT-NK-001-0001", Status: tax.StatusDetermined,
		Notice: &tax.Notice{TaxNoticeNo: "TB-1", DeterminedAt: at, DueAt: at.Add(time.Hour), TotalVND: 10,
			Items: []tax.NoticeItem{{FeeType: "registration_fee", PayerRole: "transferee", AmountVND: 10, BudgetSubItem: "2801"}}}}
	tr := &fakeTracker{}
	s := &TaxServer{PartnerBase: base(true), Tax: fakeTax{d: d}, Tracker: tr}
	req := &igv1.SubmitTaxDeclarationRequest{DeclarationRef: ref, CaseCode: "CT-NK-001-0001", CaseType: commonv1.CaseType_CASE_TYPE_TRANSFER,
		ParcelRef: "P-1", DeclaredPriceVnd: 100, Parties: []*igv1.TaxPartyRef{{Role: txv1.FeePayerRole_FEE_PAYER_ROLE_TRANSFEROR, PartyRef: "A"}}}
	if _, err := s.SubmitTaxDeclaration(context.Background(), req); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("thiếu case_id (cả trường lẫn metadata) phải INVALID_ARGUMENT")
	}
	// Dự phòng một mốc: metadata x-gddd-case-id khi trường case_id vắng.
	ctx := metadata.NewIncomingContext(context.Background(), metadata.Pairs(MetadataCaseID, caseID))
	if _, err := s.SubmitTaxDeclaration(ctx, req); err != nil || tr.in.CaseID != caseID {
		t.Fatalf("metadata dự phòng: %v %+v", err, tr.in)
	}
	other := metadata.NewIncomingContext(context.Background(), metadata.Pairs(MetadataCaseID, "0193b8a4-7c1e-7d2a-9f3b-000000000099"))
	req.CaseId = caseID
	if _, err := s.SubmitTaxDeclaration(other, req); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("case_id lệch metadata phải INVALID_ARGUMENT")
	}
	req.CaseId = "khong-phai-uuid"
	if _, err := s.SubmitTaxDeclaration(context.Background(), req); apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal("case_id sai dạng phải INVALID_ARGUMENT")
	}
	req.CaseId = caseID
	tr.in = store.TaxTracking{}
	resp, err := s.SubmitTaxDeclaration(context.Background(), req)
	if err != nil {
		t.Fatal(err)
	}
	items := resp.GetDeclaration().GetNotice().GetItems()
	if len(items) != 1 || items[0].GetFeeType() != txv1.FeeType_FEE_TYPE_REGISTRATION_FEE ||
		items[0].GetPayerRole() != txv1.FeePayerRole_FEE_PAYER_ROLE_TRANSFEREE {
		t.Fatalf("thông báo thuế: %v", resp.GetDeclaration().GetNotice())
	}
	if tr.in.CaseID != caseID || tr.in.DeclarationID != "TK-1" || tr.res == nil || tr.res.Status != tax.StatusDetermined {
		t.Fatalf("dòng theo dõi: %+v %+v", tr.in, tr.res)
	}
	ev, err := tr.res.Event("0193b8a4-7c1e-7d2a-9f3b-000000000012")
	if err != nil || ev.EventName != "tax.notice_received" {
		t.Fatal("kết quả đồng bộ phải phát tax.notice_received", err)
	}
	tr.err = store.ErrTaxKeyReused
	if _, err := s.SubmitTaxDeclaration(ctx, req); apperr.ToStatus(err).Code() != codes.AlreadyExists {
		t.Fatal("cùng declaration_ref khác hồ sơ phải ALREADY_EXISTS")
	}
}

func TestSubmitTaxDeclarationZeroPrice(t *testing.T) {
	ref := "0193b8a4-7c1e-7d2a-9f3b-000000000020"
	caseID := "0193b8a4-7c1e-7d2a-9f3b-000000000021"
	cases := []struct {
		caseType commonv1.CaseType
		price    int64
		ok       bool
	}{
		{commonv1.CaseType_CASE_TYPE_GIFT, 0, true},
		{commonv1.CaseType_CASE_TYPE_INHERITANCE, 0, true},
		{commonv1.CaseType_CASE_TYPE_TRANSFER, 0, false},
		{commonv1.CaseType_CASE_TYPE_MORTGAGE, 0, false},
		{commonv1.CaseType_CASE_TYPE_LEASE, 0, false},
		{commonv1.CaseType_CASE_TYPE_GIFT, -1, false},
	}
	for _, c := range cases {
		d := tax.Declaration{ID: "TK-2", Ref: ref, CaseCode: "CT-NK-001-0002", Status: tax.StatusProcessing}
		tr := &fakeTracker{}
		s := &TaxServer{PartnerBase: base(true), Tax: fakeTax{d: d}, Tracker: tr}
		req := &igv1.SubmitTaxDeclarationRequest{DeclarationRef: ref, CaseCode: "CT-NK-001-0002", CaseType: c.caseType, ParcelRef: "P-1",
			DeclaredPriceVnd: c.price, ReferencePriceVnd: 500, CaseId: caseID,
			Parties: []*igv1.TaxPartyRef{{Role: txv1.FeePayerRole_FEE_PAYER_ROLE_DONEE, PartyRef: "A"}}}
		_, err := s.SubmitTaxDeclaration(context.Background(), req)
		if c.ok && err != nil {
			t.Fatalf("%v giá %d phải nhận: %v", c.caseType, c.price, err)
		}
		if !c.ok && apperr.ToStatus(err).Code() != codes.InvalidArgument {
			t.Fatalf("%v giá %d phải INVALID_ARGUMENT, được %v", c.caseType, c.price, err)
		}
	}
}

func ptrStr(s string) *string { return &s }
