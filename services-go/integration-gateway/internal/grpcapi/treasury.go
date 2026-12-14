package grpcapi

import (
	"context"
	"errors"
	"log/slog"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/google/uuid"
	"google.golang.org/protobuf/types/known/timestamppb"

	"gddd-cantho/libs/go/apperr"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/treasury"
)

// maxStatementDays là số ngày giá trị tối đa một lần ListStatementEntries (treasury_service.proto, đề xuất).
const maxStatementDays = 31

// TreasuryAPI là bộ chuyển đổi Kho bạc (treasury.Client).
type TreasuryAPI interface {
	Statement(ctx context.Context, from, to time.Time) ([]treasury.Entry, error)
	RequestDisbursement(ctx context.Context, in treasury.DisbursementRequest) (treasury.Disbursement, error)
	GetDisbursement(ctx context.Context, requestID string) (treasury.Disbursement, error)
	OpenHoldingAccount(ctx context.Context, caseCode string, expectedAmountVND int64, clientRef string) (treasury.Account, error)
	GetHoldingAccount(ctx context.Context, accountNo string) (treasury.Account, error)
}

// TreasuryQueue ghi và đóng mục e_treasury_ref (store.Store).
type TreasuryQueue interface {
	QueueTreasuryRefMismatch(ctx context.Context, in store.TreasuryMismatch) (store.TreasuryQueued, error)
	CloseTreasuryRefMismatch(ctx context.Context, in store.TreasuryResolution) (string, error)
}

// TreasuryServer hiện thực TreasuryService. Sàn KHÔNG có quyền rút tiền: RequestDisbursement chỉ gửi đề nghị; không
// có đường nào tự gửi đề nghị hoàn trả khi hồ sơ tạm dừng (QD-COC-01) và không có khái niệm tranh chấp (ràng buộc 5).
type TreasuryServer struct {
	igv1.UnimplementedTreasuryServiceServer
	PartnerBase
	Treasury TreasuryAPI
	Queue    TreasuryQueue
	// HoldingAccountPerCase cho phép OpenHoldingAccount (mỗi hồ sơ một tài khoản tạm giữ). Mặc định false: dùng một
	// tài khoản tạm giữ chung trong cấu hình của transaction-service. CẦN CHỐT: CC-15.
	HoldingAccountPerCase bool
}

// ListStatementEntries đọc sao kê theo ngày giá trị, hai đầu tính cả, tối đa 31 ngày.
func (s *TreasuryServer) ListStatementEntries(ctx context.Context, req *igv1.ListStatementEntriesRequest) (*igv1.ListStatementEntriesResponse, error) {
	from, ok := calendarToTime(req.GetValueDateFrom())
	if !ok {
		return nil, invalid("value_date_from", "ngày hợp lệ, bắt buộc")
	}
	to, ok := calendarToTime(req.GetValueDateTo())
	if !ok {
		return nil, invalid("value_date_to", "ngày hợp lệ, bắt buộc")
	}
	if to.Before(from) {
		return nil, invalid("value_date_to", "không trước value_date_from")
	}
	if to.Sub(from) > (maxStatementDays-1)*24*time.Hour {
		return nil, invalid("value_date_to", "tối đa 31 ngày một lần gọi")
	}
	ctx, cancel, err := s.begin(ctx, treasury.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	items, err := s.Treasury.Statement(ctx, from, to)
	if err != nil {
		return nil, s.mapPartnerErr(ctx, treasury.EndpointCode, "list_statements", err)
	}
	resp := &igv1.ListStatementEntriesResponse{FetchedAt: timestamppb.New(s.now())}
	for _, e := range items {
		resp.Entries = append(resp.Entries, &igv1.TreasuryStatementEntry{TreasuryRef: e.TreasuryRef, AccountNo: e.AccountNo,
			Direction: e.Direction, AmountVnd: e.AmountVND, Memo: e.Memo, ValueDate: date(e.ValueDate),
			OccurredAt: timestamppb.New(e.OccurredAt)})
	}
	return resp, nil
}

// RequestDisbursement gửi ĐỀ NGHỊ chi. Kho bạc từ chối là dữ liệu (status rejected), không phải lỗi.
func (s *TreasuryServer) RequestDisbursement(ctx context.Context, req *igv1.RequestDisbursementRequest) (*igv1.RequestDisbursementResponse, error) {
	if err := requireAll("request_ref", req.GetRequestRef(), "account_no", req.GetAccountNo(),
		"beneficiary_ref", req.GetBeneficiaryRef(), "legal_basis", req.GetLegalBasis()); err != nil {
		return nil, err
	}
	if req.GetKind() != treasury.KindRelease && req.GetKind() != treasury.KindRefund {
		return nil, invalid("kind", "là release hoặc refund")
	}
	if req.GetAmountVnd() <= 0 {
		return nil, invalid("amount_vnd", "phải > 0")
	}
	ctx, cancel, err := s.begin(ctx, treasury.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	in := treasury.DisbursementRequest{RequestRef: req.GetRequestRef(), AccountNo: req.GetAccountNo(), Kind: req.GetKind(),
		AmountVND: req.GetAmountVnd(), BeneficiaryRef: req.GetBeneficiaryRef(), LegalBasis: req.GetLegalBasis()}
	d, err := s.Treasury.RequestDisbursement(ctx, in)
	if err != nil {
		return nil, s.mapPartnerErr(ctx, treasury.EndpointCode, "request_disbursement", err)
	}
	return &igv1.RequestDisbursementResponse{Disbursement: disbursementView(d)}, nil
}

// GetDisbursement tra trạng thái một đề nghị chi.
func (s *TreasuryServer) GetDisbursement(ctx context.Context, req *igv1.GetDisbursementRequest) (*igv1.GetDisbursementResponse, error) {
	if err := required("request_id", req.GetRequestId()); err != nil {
		return nil, err
	}
	ctx, cancel, err := s.begin(ctx, treasury.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	d, err := s.Treasury.GetDisbursement(ctx, strings.TrimSpace(req.GetRequestId()))
	if err != nil {
		return nil, s.mapPartnerErr(ctx, treasury.EndpointCode, "get_disbursement", err)
	}
	return &igv1.GetDisbursementResponse{Disbursement: disbursementView(d)}, nil
}

// OpenHoldingAccount mở tài khoản tạm giữ riêng của hồ sơ; chỉ khi cấu hình mỗi hồ sơ một tài khoản (CC-15), ngoài ra
// FAILED_PRECONDITION INTEGRATION_NOT_CONNECTED (chức năng chưa được bật cho đầu nối).
func (s *TreasuryServer) OpenHoldingAccount(ctx context.Context, req *igv1.OpenHoldingAccountRequest) (*igv1.OpenHoldingAccountResponse, error) {
	if err := requireAll("case_code", req.GetCaseCode(), "client_ref", req.GetClientRef()); err != nil {
		return nil, err
	}
	if req.GetExpectedAmountVnd() <= 0 {
		return nil, invalid("expected_amount_vnd", "phải > 0")
	}
	if !s.HoldingAccountPerCase {
		return nil, apperr.New(apperr.IntegrationNotConnected)
	}
	ctx, cancel, err := s.begin(ctx, treasury.EndpointCode, req.GetCaseCode())
	defer cancel()
	if err != nil {
		return nil, err
	}
	a, err := s.Treasury.OpenHoldingAccount(ctx, req.GetCaseCode(), req.GetExpectedAmountVnd(), req.GetClientRef())
	if err != nil {
		return nil, s.mapPartnerErr(ctx, treasury.EndpointCode, "open_holding_account", err)
	}
	if a.CaseCode != req.GetCaseCode() {
		return nil, contractMismatch()
	}
	return &igv1.OpenHoldingAccountResponse{Account: accountView(a)}, nil
}

// GetHoldingAccount đọc số dư, trạng thái tài khoản tạm giữ (tài khoản chung hoặc riêng của hồ sơ).
func (s *TreasuryServer) GetHoldingAccount(ctx context.Context, req *igv1.GetHoldingAccountRequest) (*igv1.GetHoldingAccountResponse, error) {
	if err := required("account_no", req.GetAccountNo()); err != nil {
		return nil, err
	}
	ctx, cancel, err := s.begin(ctx, treasury.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	a, err := s.Treasury.GetHoldingAccount(ctx, strings.TrimSpace(req.GetAccountNo()))
	if err != nil {
		return nil, s.mapPartnerErr(ctx, treasury.EndpointCode, "get_holding_account", err)
	}
	return &igv1.GetHoldingAccountResponse{Account: accountView(a)}, nil
}

func uuidField(field, v string) (string, error) {
	id, err := uuid.Parse(strings.TrimSpace(v))
	if err != nil {
		return "", invalid(field, "phải là UUID")
	}
	return id.String(), nil
}

func optUUID(field string, v *string) (string, error) {
	if v == nil {
		return "", nil
	}
	return uuidField(field, *v)
}

// QueueTreasuryRefMismatch xếp một dòng đối soát lệch thành mục e_treasury_ref. Không gọi Kho bạc.
func (s *TreasuryServer) QueueTreasuryRefMismatch(ctx context.Context, req *igv1.QueueTreasuryRefMismatchRequest) (*igv1.QueueTreasuryRefMismatchResponse, error) {
	in, err := treasuryMismatch(req)
	if err != nil {
		return nil, err
	}
	in.At = s.now()
	res, err := s.Queue.QueueTreasuryRefMismatch(ctx, in)
	if errors.Is(err, store.ErrTreasuryKeyReused) {
		return nil, apperr.New(apperr.IdempotencyKeyReused, apperr.WithCause(err))
	}
	if err != nil {
		s.Logger.ErrorContext(ctx, "không ghi được mục e_treasury_ref", slog.String("treasury_reconciliation_id", in.ReconciliationID),
			slog.Any("err", err))
		return nil, storeUnavailable()
	}
	return &igv1.QueueTreasuryRefMismatchResponse{SyncErrorId: res.SyncErrorID, Created: res.Created}, nil
}

func treasuryMismatch(req *igv1.QueueTreasuryRefMismatchRequest) (store.TreasuryMismatch, error) {
	var in store.TreasuryMismatch
	var err error
	if in.ReconciliationID, err = uuidField("treasury_reconciliation_id", req.GetTreasuryReconciliationId()); err != nil {
		return in, err
	}
	if err := requireAll("treasury_ref", req.GetTreasuryRef(), "reconciliation_status", req.GetReconciliationStatus()); err != nil {
		return in, err
	}
	if req.GetAmountVnd() <= 0 {
		return in, invalid("amount_vnd", "phải > 0")
	}
	vd, ok := calendarToTime(req.GetValueDate())
	if !ok {
		return in, invalid("value_date", "ngày hợp lệ, bắt buộc")
	}
	if !utf8.ValidString(req.GetMemo()) {
		return in, invalid("memo", "UTF-8 hợp lệ")
	}
	if in.PaymentTransactionID, err = optUUID("payment_transaction_id", req.PaymentTransactionId); err != nil {
		return in, err
	}
	if in.CaseID, err = optUUID("case_id", req.CaseId); err != nil {
		return in, err
	}
	if req.AdminUnitCode != nil && strings.TrimSpace(req.GetAdminUnitCode()) == "" {
		return in, invalid("admin_unit_code", "không được rỗng khi có mặt")
	}
	in.TreasuryRef, in.AmountVND, in.Memo = strings.TrimSpace(req.GetTreasuryRef()), req.GetAmountVnd(), req.GetMemo()
	in.ValueDate, in.ReconciliationStatus = vd.Format(time.DateOnly), strings.TrimSpace(req.GetReconciliationStatus())
	in.AdminUnitCode = strings.TrimSpace(req.GetAdminUnitCode())
	return in, nil
}

// closeActions là resolution_action nhận ở CloseTreasuryRefMismatch (docs/04 mục 3.9; chk_seq_action).
var closeActions = map[string]bool{"manual_assign": true, "no_action": true, "confirm_external": true, "confirm_platform": true}

// CloseTreasuryRefMismatch chép quyết định đã ghi ở transaction-service vào mục e_treasury_ref.
func (s *TreasuryServer) CloseTreasuryRefMismatch(ctx context.Context, req *igv1.CloseTreasuryRefMismatchRequest) (*igv1.CloseTreasuryRefMismatchResponse, error) {
	var in store.TreasuryResolution
	var err error
	if in.ReconciliationID, err = uuidField("treasury_reconciliation_id", req.GetTreasuryReconciliationId()); err != nil {
		return nil, err
	}
	if !closeActions[req.GetResolutionAction()] {
		return nil, invalid("resolution_action", "là manual_assign, no_action, confirm_external hoặc confirm_platform")
	}
	if in.ResolvedBy, err = uuidField("resolved_by_officer_id", req.GetResolvedByOfficerId()); err != nil {
		return nil, err
	}
	if in.AuditLogID, err = uuidField("resolution_audit_log_id", req.GetResolutionAuditLogId()); err != nil {
		return nil, err
	}
	if req.GetResolvedAt() == nil || !req.GetResolvedAt().IsValid() {
		return nil, invalid("resolved_at", "bắt buộc")
	}
	note := strings.TrimSpace(req.GetResolutionNote())
	if note == "" || !utf8.ValidString(note) || utf8.RuneCountInString(note) > maxNoteRunes {
		return nil, invalid("resolution_note", "bắt buộc, tối đa 1000 ký tự")
	}
	in.Action, in.ResolvedAt, in.Note = req.GetResolutionAction(), req.GetResolvedAt().AsTime(), note
	id, err := s.Queue.CloseTreasuryRefMismatch(ctx, in)
	switch {
	case errors.Is(err, store.ErrTreasuryQueueNotFound):
		return nil, apperr.New(apperr.NotFound, apperr.WithCause(err))
	case errors.Is(err, store.ErrTreasuryKeyReused):
		return nil, apperr.New(apperr.IdempotencyKeyReused, apperr.WithCause(err))
	case err != nil:
		s.Logger.ErrorContext(ctx, "không đóng được mục e_treasury_ref", slog.String("treasury_reconciliation_id", in.ReconciliationID),
			slog.Any("err", err))
		return nil, storeUnavailable()
	}
	return &igv1.CloseTreasuryRefMismatchResponse{SyncErrorId: id}, nil
}

func disbursementView(d treasury.Disbursement) *igv1.Disbursement {
	return &igv1.Disbursement{RequestId: d.RequestID, RequestRef: d.RequestRef, AccountNo: d.AccountNo, Kind: d.Kind,
		AmountVnd: d.AmountVND, Status: d.Status, RejectReason: optProto(d.RejectReason), TreasuryRef: optProto(d.TreasuryRef),
		CreatedAt: tsOrNil(&d.CreatedAt), ExecutedAt: tsOrNil(d.ExecutedAt)}
}

func accountView(a treasury.Account) *igv1.HoldingAccount {
	return &igv1.HoldingAccount{AccountNo: a.AccountNo, AccountMasked: a.AccountMasked, CaseCode: a.CaseCode,
		ExpectedAmountVnd: a.ExpectedAmountVND, BalanceVnd: a.BalanceVND, Status: a.Status, CreatedAt: tsOrNil(&a.CreatedAt),
		ClosedAt: tsOrNil(a.ClosedAt)}
}
