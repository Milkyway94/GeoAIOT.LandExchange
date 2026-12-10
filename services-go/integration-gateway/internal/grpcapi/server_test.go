package grpcapi

import (
	"context"
	"io"
	"log/slog"
	"testing"

	"google.golang.org/grpc/codes"

	"gddd-cantho/libs/go/apperr"
	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
)

type fakeIlis struct {
	p   ilis.Parcel
	err error
}

func (f fakeIlis) GetParcel(context.Context, string) (ilis.Parcel, error) { return f.p, f.err }
func (f fakeIlis) GetParcelByLocation(context.Context, string, string, string) (ilis.Parcel, error) {
	return f.p, f.err
}

type fakeCatalog map[string]platform.AdminUnit

func (f fakeCatalog) AdminUnit(_ context.Context, code string) (platform.AdminUnit, bool, error) {
	u, ok := f[code]
	return u, ok, nil
}

func srv(il IlisReader) *Server {
	return &Server{Ilis: il, Pepper: "muoi-kiem-thu-0123456789", Logger: slog.New(slog.NewTextHandler(io.Discard, nil)),
		Catalog: fakeCatalog{"92L01": {Code: "92L01", Successors: []platform.Mapping{{NewUnitCode: "92TA"}}}}}
}

func TestSnapshotMapsFields(t *testing.T) {
	p := ilis.Parcel{IlisParcelID: "ILIS-GL-000004", MapSheetNo: "31", ParcelNo: "90", LegacyAdminUnitCode: "92L01",
		LegacyAddressText: "địa chỉ cũ", AreaCentiM2: 6430, LandTypeCode: "ODT", TermType: "fixed_term", TermEndDate: "2054-06-30",
		Certificate:  &ilis.Certificate{CertificateNo: "GL 000104", Status: "issued", IssuedDate: "2019-05-17"},
		LandUsers:    []ilis.LandUser{{OwnerKind: "citizen", FullName: "Võ Văn G", NationalID: "999000000006", ShareRatio: "0.5000"}},
		Restrictions: []ilis.Restriction{{DocumentNo: "KB-1", RestrictionType: "seizure", IssuingAuthority: "THA", EffectiveFrom: "2026-11-30"}}}
	resp, err := srv(fakeIlis{p: p}).GetIlisParcelSnapshot(context.Background(),
		&igv1.GetIlisParcelSnapshotRequest{ParcelKey: &igv1.GetIlisParcelSnapshotRequest_IlisParcelId{IlisParcelId: "ILIS-GL-000004"}})
	if err != nil {
		t.Fatal(err)
	}
	if resp.GetParcel().GetAreaM2() != "64.30" || resp.GetParcel().GetAdminUnitCode() != "92TA" || resp.GetParcel().GetTermEndDate().GetYear() != 2054 {
		t.Fatalf("%+v", resp.GetParcel())
	}
	u := resp.GetLandUsers()[0]
	if string(u.GetNationalIdHash()) != string(reconcile.HashNationalID("999000000006", "muoi-kiem-thu-0123456789")) || u.GetShareRatio() != "0.5000" {
		t.Fatal("băm số định danh sai")
	}
	if resp.GetCertificates()[0].GetStatus().String() != "CERTIFICATE_STATUS_ISSUED" || resp.GetRestrictions()[0].GetRestrictionType().String() != "RESTRICTION_TYPE_SEIZURE" {
		t.Fatal("enum sai")
	}
}

func TestSnapshotErrors(t *testing.T) {
	cases := []struct {
		err  error
		code codes.Code
	}{
		{&ilis.Error{Class: ilis.ClassNotFound}, codes.NotFound},
		{&ilis.Error{Class: ilis.ClassTransport, CircuitOpen: true}, codes.Unavailable},
		{&ilis.Error{Class: ilis.ClassTransport, Deadline: true}, codes.DeadlineExceeded},
		{&ilis.Error{Class: ilis.ClassAuth}, codes.Unavailable},
	}
	req := &igv1.GetIlisParcelSnapshotRequest{ParcelKey: &igv1.GetIlisParcelSnapshotRequest_Location{
		Location: &igv1.IlisParcelLocation{MapSheetNo: "1", ParcelNo: "2", AdminUnitCode: "92TA"}}}
	for _, tc := range cases {
		_, err := srv(fakeIlis{err: tc.err}).GetIlisParcelSnapshot(context.Background(), req)
		if got := apperr.ToStatus(err).Code(); got != tc.code {
			t.Fatalf("%v: muốn %s được %s", tc.err, tc.code, got)
		}
	}
	_, err := srv(fakeIlis{}).GetIlisParcelSnapshot(context.Background(), &igv1.GetIlisParcelSnapshotRequest{})
	if apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal(err)
	}
}
