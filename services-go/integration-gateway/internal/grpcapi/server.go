// Package grpcapi hiện thực gddd.integrationgateway.v1.IlisService: đọc trực tiếp iLIS theo
// yêu cầu cho một thửa (docs/05 mục 5.2 dòng "Tra cứu theo yêu cầu", không sinh sync_job).
// Chỉ đọc; không ghi bản sao của land-parcel-service, không tự hoà giải.
package grpcapi

import (
	"context"
	"log/slog"
	"strings"
	"time"

	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	"gddd-cantho/libs/go/apperr"
	commonv1 "gddd-cantho/libs/go/gen/proto/gddd/common/v1"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
)

// IlisReader là phần adapter iLIS mà gRPC dùng.
type IlisReader interface {
	GetParcel(ctx context.Context, ilisParcelID string) (ilis.Parcel, error)
	GetParcelByLocation(ctx context.Context, adminUnitCode, mapSheetNo, parcelNo string) (ilis.Parcel, error)
}

// AdminCatalog là danh mục hành chính có phiên bản (land-parcel-service).
type AdminCatalog interface {
	AdminUnit(ctx context.Context, code string) (platform.AdminUnit, bool, error)
}

// Server hiện thực IlisService.
type Server struct {
	igv1.UnimplementedIlisServiceServer
	Ilis    IlisReader
	Catalog AdminCatalog
	Pepper  string
	Logger  *slog.Logger
	Now     func() time.Time
}

// GetIlisParcelSnapshot trả ảnh dữ liệu hiện thời của một thửa trên iLIS.
func (s *Server) GetIlisParcelSnapshot(ctx context.Context, req *igv1.GetIlisParcelSnapshotRequest) (*igv1.GetIlisParcelSnapshotResponse, error) {
	var (
		p   ilis.Parcel
		err error
	)
	switch k := req.GetParcelKey().(type) {
	case *igv1.GetIlisParcelSnapshotRequest_IlisParcelId:
		id := strings.TrimSpace(k.IlisParcelId)
		if id == "" {
			return nil, invalid("ilis_parcel_id", "không được rỗng")
		}
		p, err = s.Ilis.GetParcel(ctx, id)
	case *igv1.GetIlisParcelSnapshotRequest_Location:
		loc := k.Location
		if loc.GetMapSheetNo() == "" || loc.GetParcelNo() == "" || loc.GetAdminUnitCode() == "" {
			return nil, invalid("location", "cần đủ map_sheet_no, parcel_no, admin_unit_code")
		}
		p, err = s.Ilis.GetParcelByLocation(ctx, loc.GetAdminUnitCode(), loc.GetMapSheetNo(), loc.GetParcelNo())
	default:
		return nil, invalid("parcel_key", "phải đặt đúng một khoá")
	}
	if err != nil {
		return nil, s.mapErr(ctx, err)
	}
	now := time.Now
	if s.Now != nil {
		now = s.Now
	}
	resp := &igv1.GetIlisParcelSnapshotResponse{FetchedAt: timestamppb.New(now())}
	resp.Parcel = s.parcel(ctx, p)
	if p.Certificate != nil {
		resp.Certificates = append(resp.Certificates, certificate(*p.Certificate))
	}
	for _, u := range p.LandUsers {
		resp.LandUsers = append(resp.LandUsers, s.landUser(u))
	}
	for _, r := range p.Restrictions {
		resp.Restrictions = append(resp.Restrictions, restriction(r))
	}
	return resp, nil
}

func invalid(field, issue string) error {
	return apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: field, Issue: issue}))
}

// mapErr ánh xạ lỗi adapter sang mã gRPC theo chú thích ilis_service.proto.
func (s *Server) mapErr(ctx context.Context, err error) error {
	if ilis.IsNotFound(err) {
		return apperr.New(apperr.NotFound, apperr.WithCause(err))
	}
	e, ok := ilis.AsError(err)
	if ok && e.Deadline {
		return status.Error(codes.DeadlineExceeded, "Quá thời hạn đọc iLIS.")
	}
	s.Logger.WarnContext(ctx, "đọc iLIS theo yêu cầu lỗi", slog.String("class", string(ilis.ClassOf(err))), slog.Any("err", err))
	return apperr.New(apperr.IntegrationUnavailable, apperr.WithCause(err))
}

func (s *Server) parcel(ctx context.Context, p ilis.Parcel) *igv1.IlisParcel {
	out := &igv1.IlisParcel{
		IlisParcelId: p.IlisParcelID,
		MapSheetNo:   p.MapSheetNo,
		ParcelNo:     p.ParcelNo,
		AreaM2:       ilis.FormatCenti(p.AreaCentiM2),
		LandTypeCode: p.LandTypeCode,
		TermType:     termType(p.TermType),
		TermEndDate:  date(p.TermEndDate),
	}
	if addr := firstNonEmpty(p.AddressText, p.LegacyAddressText); addr != "" {
		out.AddressText = &addr
	}
	code := p.AdminUnitCode
	if code == "" && p.LegacyAdminUnitCode != "" && s.Catalog != nil {
		// Địa chỉ cũ trước 01/7/2025: tra danh mục có phiên bản; chỉ nhận khi giải được duy nhất.
		u, found, err := s.Catalog.AdminUnit(ctx, p.LegacyAdminUnitCode)
		if err != nil {
			s.Logger.WarnContext(ctx, "không tra được danh mục hành chính", slog.Any("err", err))
		} else {
			var legacy *platform.AdminUnit
			if found {
				legacy = &u
			}
			code = reconcile.ResolveAddress(p, legacy).AdminUnitCode
		}
	}
	if code != "" {
		out.AdminUnitCode = &code
	}
	return out
}

func firstNonEmpty(v ...string) string {
	for _, s := range v {
		if s != "" {
			return s
		}
	}
	return ""
}

func certificate(c ilis.Certificate) *igv1.IlisCertificate {
	out := &igv1.IlisCertificate{CertificateNo: c.CertificateNo, IssuedDate: date(c.IssuedDate), Status: certStatus(c.Status)}
	if c.IlisCertificateID != "" {
		v := c.IlisCertificateID
		out.IlisCertificateId = &v
	}
	if c.IssuedBy != "" {
		v := c.IssuedBy
		out.IssuedBy = &v
	}
	return out
}

func (s *Server) landUser(u ilis.LandUser) *igv1.IlisLandUser {
	out := &igv1.IlisLandUser{OwnerKind: partyKind(u.OwnerKind), FullName: u.FullName,
		NationalIdHash: reconcile.HashNationalID(u.NationalID, s.Pepper)}
	if u.ShareRatio != "" {
		v := u.ShareRatio
		out.ShareRatio = &v
	}
	return out
}

func restriction(r ilis.Restriction) *igv1.IlisRestriction {
	return &igv1.IlisRestriction{
		DocumentNo: r.DocumentNo, RestrictionType: restrictionType(r.RestrictionType),
		IssuingAuthority: r.IssuingAuthority, EffectiveFrom: date(r.EffectiveFrom), EffectiveTo: date(r.EffectiveTo),
	}
}

func date(s string) *commonv1.CalendarDate {
	if s == "" {
		return nil
	}
	t, err := time.Parse(time.DateOnly, s)
	if err != nil {
		return nil
	}
	return &commonv1.CalendarDate{Year: int32(t.Year()), Month: int32(t.Month()), Day: int32(t.Day())} //nolint:gosec // G115: năm, tháng, ngày luôn vừa int32
}

func termType(s string) commonv1.LandUseTermType {
	switch s {
	case "indefinite":
		return commonv1.LandUseTermType_LAND_USE_TERM_TYPE_INDEFINITE
	case "fixed_term":
		return commonv1.LandUseTermType_LAND_USE_TERM_TYPE_FIXED_TERM
	}
	return commonv1.LandUseTermType_LAND_USE_TERM_TYPE_UNSPECIFIED
}

func partyKind(s string) commonv1.PartyKind {
	switch s {
	case "citizen":
		return commonv1.PartyKind_PARTY_KIND_CITIZEN
	case "organization":
		return commonv1.PartyKind_PARTY_KIND_ORGANIZATION
	}
	return commonv1.PartyKind_PARTY_KIND_UNSPECIFIED
}

func certStatus(s string) lpv1.CertificateStatus {
	switch s {
	case "issued":
		return lpv1.CertificateStatus_CERTIFICATE_STATUS_ISSUED
	case "processing":
		return lpv1.CertificateStatus_CERTIFICATE_STATUS_PROCESSING
	case "not_issued":
		return lpv1.CertificateStatus_CERTIFICATE_STATUS_NOT_ISSUED
	case "revoked":
		return lpv1.CertificateStatus_CERTIFICATE_STATUS_REVOKED
	case "replaced":
		return lpv1.CertificateStatus_CERTIFICATE_STATUS_REPLACED
	}
	return lpv1.CertificateStatus_CERTIFICATE_STATUS_UNSPECIFIED
}

func restrictionType(s string) lpv1.RestrictionType {
	switch s {
	case "seizure":
		return lpv1.RestrictionType_RESTRICTION_TYPE_SEIZURE
	case "mortgage":
		return lpv1.RestrictionType_RESTRICTION_TYPE_MORTGAGE
	case "planning_recovery":
		return lpv1.RestrictionType_RESTRICTION_TYPE_PLANNING_RECOVERY
	case "court_order":
		return lpv1.RestrictionType_RESTRICTION_TYPE_COURT_ORDER
	case "other":
		return lpv1.RestrictionType_RESTRICTION_TYPE_OTHER
	}
	return lpv1.RestrictionType_RESTRICTION_TYPE_UNSPECIFIED
}
