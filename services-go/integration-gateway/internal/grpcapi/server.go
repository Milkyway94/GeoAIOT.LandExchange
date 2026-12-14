// Package grpcapi hiện thực gddd.integrationgateway.v1.IlisService: đọc trực tiếp iLIS theo
// yêu cầu cho một thửa (docs/05 mục 5.2 dòng "Tra cứu theo yêu cầu", không sinh sync_job), xếp
// yêu cầu đối chiếu của công dân vào sync_error_queue (docs/04 QT-P5) và trả trạng thái đầu nối
// iLIS (QT-P6). Không ghi về iLIS, không ghi bản sao của land-parcel-service, không tự hoà giải.
package grpcapi

import (
	"context"
	"log/slog"
	"strings"
	"time"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/protoadapt"
	"google.golang.org/protobuf/types/known/durationpb"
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
	// Reconcile ghi yêu cầu đối chiếu (QueueReconcileRequest).
	Reconcile ReconcileQueue
	// Endpoints đọc integration_endpoint (GetIlisAvailability).
	Endpoints EndpointReader
	// Breaker là bộ ngắt mạch của đầu nối iLIS trong tiến trình; nil thì chỉ dựa vào CSDL.
	Breaker CircuitReader
	Pepper  string
	Logger  *slog.Logger
	Now     func() time.Time
	// CallTimeout là thời hạn gọi iLIS theo cấu hình (GDDD_ILIS_HTTP_TIMEOUT).
	CallTimeout time.Duration
	// DeadlineMargin là khoảng dự phòng trừ khỏi thời hạn còn lại của lời gọi gRPC (LOI.md
	// mục 6). CẦN CHỐT: T1.7b-GRPC-DEADLINE-MARGIN — tài liệu chưa có giá trị.
	DeadlineMargin time.Duration
}

// GetIlisParcelSnapshot trả ảnh dữ liệu hiện thời của một thửa trên iLIS.
func (s *Server) GetIlisParcelSnapshot(ctx context.Context, req *igv1.GetIlisParcelSnapshotRequest) (*igv1.GetIlisParcelSnapshotResponse, error) {
	var (
		p   ilis.Parcel
		err error
	)
	ctx, cancel, ok := s.boundDeadline(ctx)
	defer cancel()
	if !ok {
		return nil, unavailable(&ilis.Error{Class: ilis.ClassTransport, Operation: "get_parcel", Deadline: true})
	}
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
	// Giấy đã bị thay mà iLIS còn trả cùng danh sách (docs/05 mục 5.2, task T4.C1).
	for _, c := range p.PreviousCertificates {
		resp.Certificates = append(resp.Certificates, certificate(c))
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

// boundDeadline đặt thời hạn gọi iLIS bằng giá trị nhỏ hơn giữa CallTimeout và thời hạn còn lại
// của lời gọi gRPC trừ DeadlineMargin (LOI.md mục 6), để hết hạn xảy ra ở phía service này và
// được trả UNAVAILABLE thay vì DEADLINE_EXCEEDED. ok = false khi không còn thời gian gọi.
func (s *Server) boundDeadline(ctx context.Context) (context.Context, context.CancelFunc, bool) {
	return boundDeadline(ctx, s.CallTimeout, s.DeadlineMargin)
}

func boundDeadline(ctx context.Context, callTimeout, margin time.Duration) (context.Context, context.CancelFunc, bool) {
	now := time.Now()
	var limit time.Time
	if callTimeout > 0 {
		limit = now.Add(callTimeout)
	}
	if dl, has := ctx.Deadline(); has {
		dl = dl.Add(-margin)
		if !dl.After(now) {
			return ctx, func() {}, false
		}
		if limit.IsZero() || dl.Before(limit) {
			limit = dl
		}
	}
	if limit.IsZero() {
		return ctx, func() {}, true
	}
	c, cancel := context.WithDeadline(ctx, limit)
	return c, cancel, true
}

// mapErr ánh xạ lỗi adapter sang mã gRPC theo contracts/proto/LOI.md mục 6.
func (s *Server) mapErr(ctx context.Context, err error) error {
	if ilis.IsNotFound(err) {
		return apperr.New(apperr.NotFound, apperr.WithCause(err))
	}
	s.Logger.WarnContext(ctx, "đọc iLIS theo yêu cầu lỗi", slog.String("class", string(ilis.ClassOf(err))), slog.Any("err", err))
	e, ok := ilis.AsError(err)
	if !ok {
		e = &ilis.Error{Class: ilis.ClassTransport}
	}
	return unavailable(e)
}

// MetadataErrorClass là khoá ErrorInfo.metadata mang nhóm lỗi đầu nối (LOI.md mục 6).
const MetadataErrorClass = "integration_error_class"

// unavailable dựng UNAVAILABLE, ErrorInfo.reason = INTEGRATION_UNAVAILABLE, metadata
// integration_error_class; rate_limit kèm RetryInfo khi iLIS trả Retry-After. Hết thời hạn của
// chính service này là transport.
func unavailable(e *ilis.Error) error {
	return unavailableClass(e.Class, e.RetryAfter, e.Deadline)
}

// unavailableClass là phần chung của unavailable cho mọi đầu nối (LOI.md mục 6, mục 7).
func unavailableClass(class ilis.Class, retryAfter time.Duration, deadline bool) error {
	switch class {
	case ilis.ClassTransport, ilis.ClassRateLimit, ilis.ClassAuth, ilis.ClassContract:
	default:
		class = ilis.ClassTransport
	}
	if deadline {
		class = ilis.ClassTransport
	}
	code := apperr.IntegrationUnavailable
	st := status.New(code.GRPCCode(), code.Message())
	details := []protoadapt.MessageV1{&errdetails.ErrorInfo{Reason: string(code), Domain: apperr.ErrorDomain,
		Metadata: map[string]string{MetadataErrorClass: string(class)}}}
	if class == ilis.ClassRateLimit && retryAfter > 0 {
		details = append(details, &errdetails.RetryInfo{RetryDelay: durationpb.New(retryAfter)})
	}
	withDetails, err := st.WithDetails(details...)
	if err != nil {
		return st.Err()
	}
	return withDetails.Err()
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
	if c.ReplacedByCertificateNo != "" {
		v := c.ReplacedByCertificateNo
		out.ReplacedByCertificateNo = &v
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
