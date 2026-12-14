package grpcapi

import (
	"context"
	"errors"
	"log/slog"
	"strings"
	"time"

	"google.golang.org/grpc/metadata"
	"google.golang.org/protobuf/types/known/timestamppb"

	"gddd-cantho/libs/go/apperr"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	txv1 "gddd-cantho/libs/go/gen/proto/gddd/transaction/v1"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
	"gddd-cantho/services-go/integration-gateway/internal/taxjob"
)

// MetadataCaseID là khoá metadata gRPC T3.1b dùng tạm để mang case_id của SubmitTaxDeclaration.
// Từ T3.C2 hợp đồng có SubmitTaxDeclarationRequest.case_id (trường 8); service đọc trường trước. Metadata chỉ còn
// là dự phòng MỘT mốc cho bên gọi chưa đổi (transaction-service T3.2b): BỎ ở Mốc 4 cùng hằng này và
// caseIDFromMetadata (docs/05 mục 5.7a).
const MetadataCaseID = "x-gddd-case-id"

// TaxAPI là bộ chuyển đổi cơ quan thuế (tax.Client).
type TaxAPI interface {
	SubmitDeclaration(ctx context.Context, in tax.DeclarationRequest) (tax.Declaration, error)
	GetDeclaration(ctx context.Context, id string) (tax.Declaration, error)
	ConfirmPayment(ctx context.Context, noticeNo string, in tax.ConfirmRequest) (tax.Confirmation, error)
}

// TaxTracker ghi dòng theo dõi tờ khai (store.Store).
type TaxTracker interface {
	TrackTaxDeclaration(ctx context.Context, in store.TaxTracking, res *store.TaxResult, at time.Time) (store.TaxTracking, error)
}

// TaxServer hiện thực TaxService: gọi bất đồng bộ (docs/05 mục 5.6). Sàn không tự tính thuế.
type TaxServer struct {
	igv1.UnimplementedTaxServiceServer
	PartnerBase
	Tax     TaxAPI
	Tracker TaxTracker
}

// taxCaseID lấy case_id từ trường 8 của yêu cầu; vắng thì đọc metadata x-gddd-case-id (dự phòng, bỏ ở Mốc 4).
// Có cả hai mà khác nhau: INVALID_ARGUMENT (không đoán hồ sơ nào đúng).
func taxCaseID(ctx context.Context, req *igv1.SubmitTaxDeclarationRequest) (string, error) {
	md, _ := metadata.FromIncomingContext(ctx)
	vals := md.Get(MetadataCaseID)
	if strings.TrimSpace(req.GetCaseId()) != "" {
		id, err := uuidField("case_id", req.GetCaseId())
		if err != nil {
			return "", err
		}
		if len(vals) > 0 {
			if mdID, mdErr := uuidField("case_id", vals[0]); len(vals) != 1 || mdErr != nil || mdID != id {
				return "", invalid("case_id", "case_id lệch metadata "+MetadataCaseID)
			}
		}
		return id, nil
	}
	if len(vals) != 1 {
		return "", invalid("case_id", "bắt buộc (UUID hồ sơ)")
	}
	return uuidField("case_id", vals[0])
}

func taxRequest(req *igv1.SubmitTaxDeclarationRequest) (tax.DeclarationRequest, error) {
	ref, err := uuidField("declaration_ref", req.GetDeclarationRef())
	if err != nil {
		return tax.DeclarationRequest{}, err
	}
	if err := requireAll("case_code", req.GetCaseCode(), "parcel_ref", req.GetParcelRef()); err != nil {
		return tax.DeclarationRequest{}, err
	}
	caseType := enumName(req.GetCaseType().String(), "CASE_TYPE_")
	if caseType == "" {
		return tax.DeclarationRequest{}, invalid("case_type", "bắt buộc")
	}
	if !tax.ValidDeclaredPrice(caseType, req.GetDeclaredPriceVnd()) {
		return tax.DeclarationRequest{}, invalid("declared_price_vnd", "phải > 0 (tặng cho, thừa kế: >= 0)")
	}
	if req.GetReferencePriceVnd() < 0 {
		return tax.DeclarationRequest{}, invalid("reference_price_vnd", "phải >= 0")
	}
	if len(req.GetParties()) == 0 {
		return tax.DeclarationRequest{}, invalid("parties", "ít nhất một bên")
	}
	in := tax.DeclarationRequest{DeclarationRef: ref, CaseCode: strings.TrimSpace(req.GetCaseCode()), CaseType: caseType,
		ParcelRef: req.GetParcelRef(), DeclaredPriceVND: req.GetDeclaredPriceVnd(), ReferencePriceVND: req.GetReferencePriceVnd()}
	for _, p := range req.GetParties() {
		role := enumName(p.GetRole().String(), "FEE_PAYER_ROLE_")
		if role == "" || strings.TrimSpace(p.GetPartyRef()) == "" {
			return in, invalid("parties", "mỗi bên cần role và party_ref")
		}
		in.Parties = append(in.Parties, tax.PartyRef{Role: role, Ref: p.GetPartyRef()})
	}
	return in, nil
}

// SubmitTaxDeclaration nộp tờ khai, ghi dòng theo dõi; kết quả đồng bộ (determined, rejected) phát
// tax.notice_received cùng giao dịch ghi dòng theo dõi.
func (s *TaxServer) SubmitTaxDeclaration(ctx context.Context, req *igv1.SubmitTaxDeclarationRequest) (*igv1.SubmitTaxDeclarationResponse, error) {
	in, err := taxRequest(req)
	if err != nil {
		return nil, err
	}
	caseID, err := taxCaseID(ctx, req)
	if err != nil {
		return nil, err
	}
	callCtx, cancel, err := s.begin(ctx, tax.EndpointCode, in.CaseCode)
	defer cancel()
	if err != nil {
		return nil, err
	}
	d, err := s.Tax.SubmitDeclaration(callCtx, in)
	if err != nil {
		return nil, s.mapPartnerErr(callCtx, tax.EndpointCode, "submit_declaration", err)
	}
	if d.Ref != in.DeclarationRef || d.CaseCode != in.CaseCode {
		return nil, contractMismatch()
	}
	at := s.now()
	tr := store.TaxTracking{DeclarationRef: in.DeclarationRef, DeclarationID: d.ID, CaseID: caseID, CaseCode: in.CaseCode}
	if _, err := s.Tracker.TrackTaxDeclaration(ctx, tr, taxjob.Result(ctx, tr, d, at), at); err != nil {
		if errors.Is(err, store.ErrTaxKeyReused) {
			return nil, apperr.New(apperr.IdempotencyKeyReused, apperr.WithCause(err))
		}
		s.Logger.ErrorContext(ctx, "không ghi được dòng theo dõi tờ khai", slog.String("declaration_ref", in.DeclarationRef),
			slog.Any("err", err))
		return nil, storeUnavailable()
	}
	return &igv1.SubmitTaxDeclarationResponse{Declaration: declarationView(d)}, nil
}

// GetTaxDeclaration đọc lại một tờ khai.
func (s *TaxServer) GetTaxDeclaration(ctx context.Context, req *igv1.GetTaxDeclarationRequest) (*igv1.GetTaxDeclarationResponse, error) {
	if err := required("declaration_id", req.GetDeclarationId()); err != nil {
		return nil, err
	}
	ctx, cancel, err := s.begin(ctx, tax.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	d, err := s.Tax.GetDeclaration(ctx, strings.TrimSpace(req.GetDeclarationId()))
	if err != nil {
		return nil, s.mapPartnerErr(ctx, tax.EndpointCode, "get_declaration", err)
	}
	return &igv1.GetTaxDeclarationResponse{Declaration: declarationView(d)}, nil
}

// ConfirmTaxPayment báo cơ quan thuế khoản đã nộp và đã đối soát khớp. Từ chối có chủ đích là business.
func (s *TaxServer) ConfirmTaxPayment(ctx context.Context, req *igv1.ConfirmTaxPaymentRequest) (*igv1.ConfirmTaxPaymentResponse, error) {
	if err := requireAll("tax_notice_no", req.GetTaxNoticeNo(), "confirmation_ref", req.GetConfirmationRef(),
		"treasury_ref", req.GetTreasuryRef()); err != nil {
		return nil, err
	}
	if req.GetAmountVnd() <= 0 {
		return nil, invalid("amount_vnd", "phải > 0")
	}
	if req.GetPaidAt() == nil || !req.GetPaidAt().IsValid() {
		return nil, invalid("paid_at", "bắt buộc")
	}
	ctx, cancel, err := s.begin(ctx, tax.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	c, err := s.Tax.ConfirmPayment(ctx, req.GetTaxNoticeNo(), tax.ConfirmRequest{ConfirmationRef: req.GetConfirmationRef(),
		AmountVND: req.GetAmountVnd(), TreasuryRef: req.GetTreasuryRef(), PaidAt: req.GetPaidAt().AsTime()})
	if err != nil {
		return nil, s.mapPartnerErr(ctx, tax.EndpointCode, "confirm_payment", err)
	}
	return &igv1.ConfirmTaxPaymentResponse{ConfirmationRef: c.ConfirmationRef, Status: c.Status,
		ConfirmedAt: timestamppb.New(c.ConfirmedAt)}, nil
}

func declarationView(d tax.Declaration) *igv1.TaxDeclaration {
	out := &igv1.TaxDeclaration{DeclarationId: d.ID, DeclarationRef: d.Ref, CaseCode: d.CaseCode, Status: d.Status,
		ReceivedAt: tsOrNil(&d.ReceivedAt), RejectReason: optProto(d.RejectReason)}
	if n := d.Notice; n != nil {
		tn := &igv1.TaxNotice{TaxNoticeNo: n.TaxNoticeNo, DeterminedAt: timestamppb.New(n.DeterminedAt),
			DueAt: timestamppb.New(n.DueAt), TotalVnd: n.TotalVND, Exemption: optProto(n.Exemption)}
		for _, it := range n.Items {
			tn.Items = append(tn.Items, &igv1.TaxNoticeItem{FeeType: feeType(it.FeeType), PayerRole: payerRole(it.PayerRole),
				AmountVnd: it.AmountVND, BudgetSubItem: it.BudgetSubItem, RateDesc: optProto(it.RateDesc),
				WaiveReason: optProto(it.WaiveReason)})
		}
		out.Notice = tn
	}
	return out
}

func feeType(s string) txv1.FeeType {
	if v, ok := txv1.FeeType_value["FEE_TYPE_"+strings.ToUpper(s)]; ok {
		return txv1.FeeType(v)
	}
	return txv1.FeeType_FEE_TYPE_UNSPECIFIED
}

func payerRole(s string) txv1.FeePayerRole {
	if v, ok := txv1.FeePayerRole_value["FEE_PAYER_ROLE_"+strings.ToUpper(s)]; ok {
		return txv1.FeePayerRole(v)
	}
	return txv1.FeePayerRole_FEE_PAYER_ROLE_UNSPECIFIED
}
