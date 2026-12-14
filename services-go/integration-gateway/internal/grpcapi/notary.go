package grpcapi

import (
	"context"
	"strings"
	"time"

	commonv1 "gddd-cantho/libs/go/gen/proto/gddd/common/v1"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	"gddd-cantho/services-go/integration-gateway/internal/notary"
)

// NotaryAPI là bộ chuyển đổi công chứng (notary.Client).
type NotaryAPI interface {
	SubmitDossier(ctx context.Context, in notary.DossierRequest) (notary.Dossier, error)
	GetDossier(ctx context.Context, id string) (notary.Dossier, error)
}

// NotaryServer hiện thực NotaryService. Kết quả công chứng về qua webhook và notary.result_received; sàn không thay
// công chứng viên kết luận.
type NotaryServer struct {
	igv1.UnimplementedNotaryServiceServer
	PartnerBase
	Notary NotaryAPI
}

// article55Value kiểm giá trị VerificationResult của sàn (pass, fail, manual_check) và gửi nguyên giá trị: từ T3.C2
// giả lập infra/mocks/notary dùng đúng từ vựng này, bỏ ánh xạ manual_check → manual_review của T3.1 (docs/05 mục
// 5.7a). Chỉ thêm ánh xạ khi đặc tả thật của đối tác khác (CẦN CHỐT: CC-18).
func article55Value(field, v string) (string, error) {
	switch v {
	case "pass", "fail", "manual_check":
		return v, nil
	}
	return "", invalid("article55."+field, "là pass, fail hoặc manual_check")
}

func notaryArticle55(a *igv1.NotaryArticle55Result) (notary.Article55Result, error) {
	if a == nil {
		return notary.Article55Result{}, invalid("article55", "bắt buộc")
	}
	var out notary.Article55Result
	// Điều 55 đúng bốn khoản; "không bị hạn chế quyền" là kiểm bổ sung thứ năm, gửi riêng, không gộp.
	pairs := []struct {
		field, in string
		dst       *string
	}{{"clause_1", a.GetClause_1(), &out.Clause1}, {"clause_2", a.GetClause_2(), &out.Clause2},
		{"clause_3", a.GetClause_3(), &out.Clause3}, {"clause_4", a.GetClause_4(), &out.Clause4},
		{"not_restricted", a.GetNotRestricted(), &out.NotRestricted}}
	for _, p := range pairs {
		v, err := article55Value(p.field, p.in)
		if err != nil {
			return out, err
		}
		*p.dst = v
	}
	if a.GetCourtDataAsOf() != nil {
		out.CourtDataAsOf = a.GetCourtDataAsOf().AsTime().Format(time.RFC3339)
	}
	out.CourtDataNotes = a.GetCourtDataNote()
	return out, nil
}

func notaryRequest(req *igv1.SubmitNotaryDossierRequest) (notary.DossierRequest, error) {
	if err := requireAll("dossier_ref", req.GetDossierRef(), "case_code", req.GetCaseCode(), "parcel_ref", req.GetParcelRef()); err != nil {
		return notary.DossierRequest{}, err
	}
	caseType := enumName(req.GetCaseType().String(), "CASE_TYPE_")
	if caseType == "" || req.GetCaseType() == commonv1.CaseType_CASE_TYPE_UNSPECIFIED {
		return notary.DossierRequest{}, invalid("case_type", "bắt buộc")
	}
	if req.GetPriceVnd() < 0 {
		return notary.DossierRequest{}, invalid("price_vnd", "phải >= 0")
	}
	if req.GetRestrictionRecheckResult() != notary.RecheckClear {
		return notary.DossierRequest{}, invalid("restriction_recheck_result", "chỉ nhận clear; kiểm lại ngăn chặn trước khi gửi")
	}
	if req.GetRestrictionRecheckAt() == nil || !req.GetRestrictionRecheckAt().IsValid() {
		return notary.DossierRequest{}, invalid("restriction_recheck_at", "bắt buộc")
	}
	if len(req.GetPartyRefs()) < 2 {
		return notary.DossierRequest{}, invalid("party_refs", "ít nhất hai bên")
	}
	for _, r := range req.GetPartyRefs() {
		if strings.TrimSpace(r) == "" {
			return notary.DossierRequest{}, invalid("party_refs", "không được rỗng")
		}
	}
	a55, err := notaryArticle55(req.GetArticle55())
	if err != nil {
		return notary.DossierRequest{}, err
	}
	return notary.DossierRequest{DossierRef: req.GetDossierRef(), CaseCode: req.GetCaseCode(), CaseType: caseType,
		ParcelRef: req.GetParcelRef(), PriceVND: req.GetPriceVnd(), Article55: a55, RestrictionRecheck: notary.RecheckClear,
		RestrictionCheckAt: req.GetRestrictionRecheckAt().AsTime(), PartyRefs: append([]string(nil), req.GetPartyRefs()...),
		AuthorizationDocRef: req.GetAuthorizationDocumentRef()}, nil
}

// SubmitNotaryDossier gửi hồ sơ sang công chứng. Từ chối tiếp nhận (422 đối tác) là business.
func (s *NotaryServer) SubmitNotaryDossier(ctx context.Context, req *igv1.SubmitNotaryDossierRequest) (*igv1.SubmitNotaryDossierResponse, error) {
	in, err := notaryRequest(req)
	if err != nil {
		return nil, err
	}
	ctx, cancel, err := s.begin(ctx, notary.EndpointCode, in.CaseCode)
	defer cancel()
	if err != nil {
		return nil, err
	}
	d, err := s.Notary.SubmitDossier(ctx, in)
	if err != nil {
		return nil, s.mapPartnerErr(ctx, notary.EndpointCode, "submit_dossier", err)
	}
	if d.Ref != in.DossierRef || d.CaseCode != in.CaseCode {
		return nil, contractMismatch()
	}
	return &igv1.SubmitNotaryDossierResponse{Dossier: dossierView(d)}, nil
}

// GetNotaryDossier đọc lại một hồ sơ công chứng.
func (s *NotaryServer) GetNotaryDossier(ctx context.Context, req *igv1.GetNotaryDossierRequest) (*igv1.GetNotaryDossierResponse, error) {
	if err := required("dossier_id", req.GetDossierId()); err != nil {
		return nil, err
	}
	ctx, cancel, err := s.begin(ctx, notary.EndpointCode, "")
	defer cancel()
	if err != nil {
		return nil, err
	}
	d, err := s.Notary.GetDossier(ctx, strings.TrimSpace(req.GetDossierId()))
	if err != nil {
		return nil, s.mapPartnerErr(ctx, notary.EndpointCode, "get_dossier", err)
	}
	return &igv1.GetNotaryDossierResponse{Dossier: dossierView(d)}, nil
}

func dossierView(d notary.Dossier) *igv1.NotaryDossier {
	return &igv1.NotaryDossier{DossierId: d.ID, DossierRef: d.Ref, CaseCode: d.CaseCode, Status: d.Status,
		ReceivedAt: tsOrNil(&d.ReceivedAt), NotaryRef: optProto(d.NotaryRef), ContractNo: optProto(d.ContractNo),
		NotarizedAt: tsOrNil(d.NotarizedAt), RefusalReason: optProto(d.RefusalReason)}
}
