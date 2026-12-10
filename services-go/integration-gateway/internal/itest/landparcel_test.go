//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strconv"

	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"

	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
)

// fakeLandParcel là LandParcelService giả: bản sao trên sàn của 8 thửa giả lập, đúng như iLIS ở
// kịch bản normal (mã đơn vị hiện hành và mã cũ đều tra được), danh mục hành chính có phiên bản.
type fakeLandParcel struct {
	lpv1.UnimplementedLandParcelServiceServer
	parcels  map[string]*lpv1.Parcel // khoá: id
	certs    map[string][]*lpv1.Certificate
	owners   map[string][]*lpv1.ParcelOwner
	byLoc    map[string][]string // khoá: mã đơn vị|tờ|thửa
	units    map[string]*lpv1.AdminUnit
	mappings map[string][]*lpv1.AdminUnitMapping
	byIlis   map[string]string
}

type mockParcel struct {
	IlisParcelID        string   `json:"ilis_parcel_id"`
	MapSheetNo          string   `json:"map_sheet_no"`
	ParcelNo            string   `json:"parcel_no"`
	AdminUnitCode       *string  `json:"admin_unit_code"`
	LegacyAdminUnitCode *string  `json:"legacy_admin_unit_code"`
	AreaM2              float64  `json:"area_m2"`
	Certificate         *mockGCN `json:"certificate"`
	LandUsers           []struct {
		FullName         string `json:"full_name"`
		NationalID       string `json:"national_id"`
		NationalIDMasked string `json:"national_id_masked"`
	} `json:"land_users"`
}

type mockGCN struct {
	CertificateNo string  `json:"certificate_no"`
	Status        string  `json:"status"`
	AreaM2        float64 `json:"area_m2"`
}

var certStatus = map[string]lpv1.CertificateStatus{
	"issued": lpv1.CertificateStatus_CERTIFICATE_STATUS_ISSUED, "processing": lpv1.CertificateStatus_CERTIFICATE_STATUS_PROCESSING,
	"not_issued": lpv1.CertificateStatus_CERTIFICATE_STATUS_NOT_ISSUED, "revoked": lpv1.CertificateStatus_CERTIFICATE_STATUS_REVOKED,
	"replaced": lpv1.CertificateStatus_CERTIFICATE_STATUS_REPLACED,
}

func area(v float64) string { return strconv.FormatFloat(v, 'f', 2, 64) }

func loadFakeLandParcel(dir, pepper string) (*fakeLandParcel, error) {
	f := &fakeLandParcel{parcels: map[string]*lpv1.Parcel{}, certs: map[string][]*lpv1.Certificate{},
		owners: map[string][]*lpv1.ParcelOwner{}, byLoc: map[string][]string{}, units: map[string]*lpv1.AdminUnit{},
		mappings: map[string][]*lpv1.AdminUnitMapping{}, byIlis: map[string]string{}}
	raw, err := os.ReadFile(filepath.Join(dir, "parcels.json"))
	if err != nil {
		return nil, err
	}
	var doc struct {
		Parcels []mockParcel `json:"parcels"`
	}
	if err := json.Unmarshal(raw, &doc); err != nil {
		return nil, err
	}
	for i, p := range doc.Parcels {
		id := fmt.Sprintf("0193b8a4-7c1e-7d2a-9f3b-%012d", i+1)
		ilisID := p.IlisParcelID
		pp := &lpv1.Parcel{Id: id, IlisParcelId: &ilisID, MapSheetNo: p.MapSheetNo, ParcelNo: p.ParcelNo, AreaM2: area(p.AreaM2)}
		if p.AdminUnitCode != nil {
			pp.AdminUnitCode = *p.AdminUnitCode
			f.byLoc[*p.AdminUnitCode+"|"+p.MapSheetNo+"|"+p.ParcelNo] = append(f.byLoc[*p.AdminUnitCode+"|"+p.MapSheetNo+"|"+p.ParcelNo], id)
		}
		if p.LegacyAdminUnitCode != nil {
			pp.LegacyAdminUnitCode = p.LegacyAdminUnitCode
			k := *p.LegacyAdminUnitCode + "|" + p.MapSheetNo + "|" + p.ParcelNo
			f.byLoc[k] = append(f.byLoc[k], id)
		}
		f.parcels[id] = pp
		f.byIlis[ilisID] = id
		if p.Certificate != nil {
			a := area(p.Certificate.AreaM2)
			f.certs[id] = []*lpv1.Certificate{{Id: id, ParcelId: id, CertificateNo: p.Certificate.CertificateNo,
				Status: certStatus[p.Certificate.Status], AreaM2: &a}}
		}
		for _, u := range p.LandUsers {
			masked := u.NationalIDMasked
			f.owners[id] = append(f.owners[id], &lpv1.ParcelOwner{FullName: u.FullName,
				NationalIdHash: reconcile.HashNationalID(u.NationalID, pepper), NationalIdMasked: &masked})
		}
	}
	raw, err = os.ReadFile(filepath.Join(dir, "admin-units.json"))
	if err != nil {
		return nil, err
	}
	var units struct {
		Current []struct{ Code, Name string } `json:"current"`
		Legacy  []struct{ Code, Name string } `json:"legacy"`
		Mapping []struct {
			OldUnitCode string `json:"old_unit_code"`
			NewUnitCode string `json:"new_unit_code"`
			IsAmbiguous bool   `json:"is_ambiguous"`
		} `json:"mapping"`
	}
	if err := json.Unmarshal(raw, &units); err != nil {
		return nil, err
	}
	for _, u := range units.Current {
		f.units[u.Code] = &lpv1.AdminUnit{Code: u.Code, Name: u.Name, Status: lpv1.AdminUnitStatus_ADMIN_UNIT_STATUS_ACTIVE}
	}
	for _, u := range units.Legacy {
		f.units[u.Code] = &lpv1.AdminUnit{Code: u.Code, Name: u.Name, Status: lpv1.AdminUnitStatus_ADMIN_UNIT_STATUS_MERGED}
	}
	for _, m := range units.Mapping {
		f.mappings[m.OldUnitCode] = append(f.mappings[m.OldUnitCode],
			&lpv1.AdminUnitMapping{OldUnitCode: m.OldUnitCode, NewUnitCode: m.NewUnitCode, IsAmbiguous: m.IsAmbiguous})
	}
	return f, nil
}

func (f *fakeLandParcel) idOf(ilisID string) string { return f.byIlis[ilisID] }

func (f *fakeLandParcel) GetParcel(_ context.Context, r *lpv1.GetParcelRequest) (*lpv1.GetParcelResponse, error) {
	p, ok := f.parcels[r.GetParcelId()]
	if !ok {
		return nil, status.Error(codes.NotFound, "không có thửa")
	}
	return &lpv1.GetParcelResponse{Parcel: p, Certificates: f.certs[p.GetId()]}, nil
}

func (f *fakeLandParcel) GetParcelByLocation(_ context.Context, r *lpv1.GetParcelByLocationRequest) (*lpv1.GetParcelByLocationResponse, error) {
	resp := &lpv1.GetParcelByLocationResponse{RequestedAdminUnit: f.units[r.GetAdminUnitCode()]}
	for _, id := range f.byLoc[r.GetAdminUnitCode()+"|"+r.GetMapSheetNo()+"|"+r.GetParcelNo()] {
		resp.Parcels = append(resp.Parcels, f.parcels[id])
	}
	return resp, nil
}

func (f *fakeLandParcel) ListParcelOwners(_ context.Context, r *lpv1.ListParcelOwnersRequest) (*lpv1.ListParcelOwnersResponse, error) {
	return &lpv1.ListParcelOwnersResponse{Owners: f.owners[r.GetParcelId()]}, nil
}

func (f *fakeLandParcel) GetAdminUnit(_ context.Context, r *lpv1.GetAdminUnitRequest) (*lpv1.GetAdminUnitResponse, error) {
	u, ok := f.units[r.GetCode()]
	if !ok {
		return nil, status.Error(codes.NotFound, "không có đơn vị")
	}
	return &lpv1.GetAdminUnitResponse{AdminUnit: u, SuccessorMappings: f.mappings[r.GetCode()]}, nil
}
