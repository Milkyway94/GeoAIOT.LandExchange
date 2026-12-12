// Package platform đọc bản sao thửa đất và danh mục hành chính theo phiên bản của
// land-parcel-service qua gRPC (contracts/proto/gddd/landparcel/v1). integration-gateway
// không có quyền đọc bảng của land-parcel-service (db/README.md, ma trận quyền), nên so khớp
// với bản ghi hiện có của sàn đi qua đường này.
package platform

import (
	"context"
	"errors"
	"fmt"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"

	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
)

// ErrUnavailable báo land-parcel-service không trả lời được; phiên đồng bộ ghi nhận lỗi kỹ
// thuật, không đưa vào hàng đợi lỗi đồng bộ.
var ErrUnavailable = errors.New("land-parcel-service không khả dụng")

// Parcel là bản sao thửa của sàn, chỉ các trường cần so khớp.
type Parcel struct {
	ID            string
	IlisParcelID  string
	MapSheetNo    string
	ParcelNo      string
	AdminUnitCode string
	// AreaCentiM2Cadastral là land_parcel.area_m2_cadastral (phần trăm m²); 0 khi trống.
	AreaCentiM2Cadastral int64
	AreaCentiM2          int64
	Certificates         []Certificate
}

// Certificate là Giấy chứng nhận trên bản sao của sàn.
type Certificate struct {
	ID            string
	CertificateNo string
	// Status là enum certificate_status dạng chữ thường.
	Status      string
	AreaCentiM2 int64
}

// Owner là chủ sử dụng đang hiệu lực trên bản sao của sàn. FullName là dữ liệu cá nhân.
type Owner struct {
	FullName         string
	NationalIDHash   []byte
	NationalIDMasked string
}

// AdminUnit là đơn vị hành chính (kể cả bản ghi trước 01/7/2025) và các dòng ánh xạ sang đơn
// vị hiện hành. Không có cấp huyện.
type AdminUnit struct {
	Code       string
	Active     bool
	Successors []Mapping
}

// Mapping là một dòng admin_unit_mapping.
type Mapping struct {
	NewUnitCode string
	IsAmbiguous bool
}

// Reader là phần land-parcel-service mà đồng bộ và gRPC cần.
type Reader interface {
	// FindParcels trả các thửa khớp số tờ, số thửa, mã đơn vị (hiện hành hoặc mã cũ).
	FindParcels(ctx context.Context, adminUnitCode, mapSheetNo, parcelNo string) ([]Parcel, error)
	// Owners trả chủ sử dụng đang hiệu lực.
	Owners(ctx context.Context, parcelID string) ([]Owner, error)
	// AdminUnit trả đơn vị hành chính; found = false khi không có mã này.
	AdminUnit(ctx context.Context, code string) (unit AdminUnit, found bool, err error)
}

// GRPCReader hiện thực Reader bằng client gRPC LandParcelService.
type GRPCReader struct {
	client lpv1.LandParcelServiceClient
}

// NewGRPCReader dựng Reader trên kết nối gRPC đã mở.
func NewGRPCReader(cc grpc.ClientConnInterface) *GRPCReader {
	return &GRPCReader{client: lpv1.NewLandParcelServiceClient(cc)}
}

func wrap(op string, err error) error {
	return fmt.Errorf("%s: %w: %v", op, ErrUnavailable, status.Convert(err).Message())
}

// FindParcels gọi GetParcelByLocation rồi GetParcel để lấy Giấy chứng nhận.
func (r *GRPCReader) FindParcels(ctx context.Context, adminUnitCode, mapSheetNo, parcelNo string) ([]Parcel, error) {
	resp, err := r.client.GetParcelByLocation(ctx, &lpv1.GetParcelByLocationRequest{
		MapSheetNo: mapSheetNo, ParcelNo: parcelNo, AdminUnitCode: adminUnitCode,
	})
	if err != nil {
		if status.Code(err) == codes.NotFound {
			return nil, nil
		}
		return nil, wrap("GetParcelByLocation", err)
	}
	out := make([]Parcel, 0, len(resp.GetParcels()))
	for _, p := range resp.GetParcels() {
		full, err := r.client.GetParcel(ctx, &lpv1.GetParcelRequest{ParcelId: p.GetId()})
		if err != nil {
			return nil, wrap("GetParcel", err)
		}
		out = append(out, fromProto(full.GetParcel(), full.GetCertificates()))
	}
	return out, nil
}

func centi(s string) int64 {
	if s == "" {
		return 0
	}
	v, err := ilis.ParseCenti(s)
	if err != nil {
		return 0
	}
	return v
}

func fromProto(p *lpv1.Parcel, certs []*lpv1.Certificate) Parcel {
	out := Parcel{
		ID:                   p.GetId(),
		IlisParcelID:         p.GetIlisParcelId(),
		MapSheetNo:           p.GetMapSheetNo(),
		ParcelNo:             p.GetParcelNo(),
		AdminUnitCode:        p.GetAdminUnitCode(),
		AreaCentiM2:          centi(p.GetAreaM2()),
		AreaCentiM2Cadastral: centi(p.GetAreaM2Cadastral()),
	}
	for _, c := range certs {
		out.Certificates = append(out.Certificates, Certificate{
			ID:            c.GetId(),
			CertificateNo: c.GetCertificateNo(),
			Status:        CertificateStatusName(c.GetStatus()),
			AreaCentiM2:   centi(c.GetAreaM2()),
		})
	}
	return out
}

// CertificateStatusName đổi enum proto sang giá trị certificate_status của db/.
func CertificateStatusName(s lpv1.CertificateStatus) string {
	switch s {
	case lpv1.CertificateStatus_CERTIFICATE_STATUS_ISSUED:
		return "issued"
	case lpv1.CertificateStatus_CERTIFICATE_STATUS_PROCESSING:
		return "processing"
	case lpv1.CertificateStatus_CERTIFICATE_STATUS_NOT_ISSUED:
		return "not_issued"
	case lpv1.CertificateStatus_CERTIFICATE_STATUS_REVOKED:
		return "revoked"
	case lpv1.CertificateStatus_CERTIFICATE_STATUS_REPLACED:
		return "replaced"
	}
	return ""
}

// Owners gọi ListParcelOwners, chỉ giữ chủ đang hiệu lực (không có valid_to).
func (r *GRPCReader) Owners(ctx context.Context, parcelID string) ([]Owner, error) {
	resp, err := r.client.ListParcelOwners(ctx, &lpv1.ListParcelOwnersRequest{ParcelId: parcelID})
	if err != nil {
		if status.Code(err) == codes.NotFound {
			return nil, nil
		}
		return nil, wrap("ListParcelOwners", err)
	}
	var out []Owner
	for _, o := range resp.GetOwners() {
		if o.ValidTo != nil {
			continue
		}
		out = append(out, Owner{FullName: o.GetFullName(), NationalIDHash: o.GetNationalIdHash(), NationalIDMasked: o.GetNationalIdMasked()})
	}
	return out, nil
}

// AdminUnit gọi GetAdminUnit.
func (r *GRPCReader) AdminUnit(ctx context.Context, code string) (AdminUnit, bool, error) {
	resp, err := r.client.GetAdminUnit(ctx, &lpv1.GetAdminUnitRequest{Code: code})
	if err != nil {
		if status.Code(err) == codes.NotFound {
			return AdminUnit{}, false, nil
		}
		return AdminUnit{}, false, wrap("GetAdminUnit", err)
	}
	u := AdminUnit{Code: resp.GetAdminUnit().GetCode(),
		Active: resp.GetAdminUnit().GetStatus() == lpv1.AdminUnitStatus_ADMIN_UNIT_STATUS_ACTIVE}
	for _, m := range resp.GetSuccessorMappings() {
		u.Successors = append(u.Successors, Mapping{NewUnitCode: m.GetNewUnitCode(), IsAmbiguous: m.GetIsAmbiguous()})
	}
	return u, true, nil
}
