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

func errorClassOf(t *testing.T, err error) (codes.Code, string, string, *errdetails.RetryInfo) {
	t.Helper()
	st := apperr.ToStatus(err)
	var reason, class string
	var ri *errdetails.RetryInfo
	for _, d := range st.Details() {
		switch v := d.(type) {
		case *errdetails.ErrorInfo:
			reason, class = v.GetReason(), v.GetMetadata()[MetadataErrorClass]
		case *errdetails.RetryInfo:
			ri = v
		}
	}
	return st.Code(), reason, class, ri
}

func TestSnapshotErrors(t *testing.T) {
	cases := []struct {
		name   string
		err    error
		code   codes.Code
		reason string
		class  string
		retry  time.Duration
	}{
		{"not_found", &ilis.Error{Class: ilis.ClassNotFound}, codes.NotFound, "NOT_FOUND", "", 0},
		{"circuit_open", &ilis.Error{Class: ilis.ClassTransport, CircuitOpen: true}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "transport", 0},
		{"deadline", &ilis.Error{Class: ilis.ClassTransport, Deadline: true}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "transport", 0},
		{"transport", &ilis.Error{Class: ilis.ClassTransport, HTTPStatus: 503, Attempts: 6}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "transport", 0},
		{"rate_limit_retry_after", &ilis.Error{Class: ilis.ClassRateLimit, HTTPStatus: 429, RetryAfter: 300 * time.Second}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "rate_limit", 300 * time.Second},
		{"rate_limit", &ilis.Error{Class: ilis.ClassRateLimit, HTTPStatus: 429}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "rate_limit", 0},
		{"auth", &ilis.Error{Class: ilis.ClassAuth, HTTPStatus: 401}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "auth", 0},
		{"contract", &ilis.Error{Class: ilis.ClassContract}, codes.Unavailable, "INTEGRATION_UNAVAILABLE", "contract", 0},
		{"lỗi lạ", errors.New("x"), codes.Unavailable, "INTEGRATION_UNAVAILABLE", "transport", 0},
	}
	req := &igv1.GetIlisParcelSnapshotRequest{ParcelKey: &igv1.GetIlisParcelSnapshotRequest_Location{
		Location: &igv1.IlisParcelLocation{MapSheetNo: "1", ParcelNo: "2", AdminUnitCode: "92TA"}}}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			_, err := srv(fakeIlis{err: tc.err}).GetIlisParcelSnapshot(context.Background(), req)
			code, reason, class, ri := errorClassOf(t, err)
			if code != tc.code || reason != tc.reason || class != tc.class {
				t.Fatalf("muốn %s/%s/%s, được %s/%s/%s", tc.code, tc.reason, tc.class, code, reason, class)
			}
			if tc.retry > 0 && (ri == nil || ri.GetRetryDelay().AsDuration() != tc.retry) {
				t.Fatalf("thiếu RetryInfo %v: %v", tc.retry, ri)
			}
			if tc.retry == 0 && ri != nil {
				t.Fatalf("không được có RetryInfo: %v", ri)
			}
		})
	}
	_, err := srv(fakeIlis{}).GetIlisParcelSnapshot(context.Background(), &igv1.GetIlisParcelSnapshotRequest{})
	if apperr.ToStatus(err).Code() != codes.InvalidArgument {
		t.Fatal(err)
	}
}

// blockingIlis chờ đến khi ctx hết hạn, như iLIS không phản hồi; trả lỗi như adapter thật.
type blockingIlis struct{ deadline chan time.Time }

func (b blockingIlis) wait(ctx context.Context) (ilis.Parcel, error) {
	dl, _ := ctx.Deadline()
	b.deadline <- dl
	<-ctx.Done()
	return ilis.Parcel{}, &ilis.Error{Class: ilis.ClassTransport, Deadline: true, Operation: "get_parcel"}
}
func (b blockingIlis) GetParcel(ctx context.Context, _ string) (ilis.Parcel, error) {
	return b.wait(ctx)
}
func (b blockingIlis) GetParcelByLocation(ctx context.Context, _, _, _ string) (ilis.Parcel, error) {
	return b.wait(ctx)
}

// Thời hạn gọi iLIS nhỏ hơn thời hạn của bên gọi trừ dự phòng: hết hạn trả UNAVAILABLE, không
// để DEADLINE_EXCEEDED lọt ra.
func TestDeadlineBoundedBelowCaller(t *testing.T) {
	b := blockingIlis{deadline: make(chan time.Time, 1)}
	s := srv(b)
	s.CallTimeout, s.DeadlineMargin = time.Minute, 50*time.Millisecond
	ctx, cancel := context.WithTimeout(context.Background(), 300*time.Millisecond)
	defer cancel()
	callerDL, _ := ctx.Deadline()
	_, err := s.GetIlisParcelSnapshot(ctx, byLocation())
	if got := <-b.deadline; !got.Before(callerDL.Add(-40 * time.Millisecond)) {
		t.Fatalf("thời hạn gọi iLIS %v phải trước thời hạn bên gọi %v trừ dự phòng", got, callerDL)
	}
	if ctx.Err() != nil {
		t.Fatal("service phải trả lời trước khi thời hạn của bên gọi hết")
	}
	if code, _, class, _ := errorClassOf(t, err); code != codes.Unavailable || class != "transport" {
		t.Fatal(code, class)
	}
	// Không có thời hạn của bên gọi: dùng CallTimeout.
	s.CallTimeout = 100 * time.Millisecond
	start := time.Now()
	_, err = s.GetIlisParcelSnapshot(context.Background(), byLocation())
	if got := <-b.deadline; got.Sub(start) > time.Second {
		t.Fatalf("phải dùng CallTimeout, được %v", got.Sub(start))
	}
	if code, _, _, _ := errorClassOf(t, err); code != codes.Unavailable {
		t.Fatal(code)
	}
	// Thời hạn còn lại không đủ khoảng dự phòng: trả ngay, không gọi iLIS.
	s.DeadlineMargin = time.Second
	ctx2, cancel2 := context.WithTimeout(context.Background(), 500*time.Millisecond)
	defer cancel2()
	_, err = s.GetIlisParcelSnapshot(ctx2, byLocation())
	if code, _, class, _ := errorClassOf(t, err); code != codes.Unavailable || class != "transport" {
		t.Fatal(code, class)
	}
	if len(b.deadline) != 0 {
		t.Fatal("không được gọi iLIS khi hết thời gian")
	}
}

func byLocation() *igv1.GetIlisParcelSnapshotRequest {
	return &igv1.GetIlisParcelSnapshotRequest{ParcelKey: &igv1.GetIlisParcelSnapshotRequest_Location{
		Location: &igv1.IlisParcelLocation{MapSheetNo: "1", ParcelNo: "2", AdminUnitCode: "92TA"}}}
}

// IlisCertificate.replaced_by_certificate_no (trường 6, task T4.C1): có khi iLIS báo, vắng khi không.
func TestCertificateReplacedBy(t *testing.T) {
	if c := certificate(ilis.Certificate{CertificateNo: "GL 000090", Status: "replaced", ReplacedByCertificateNo: "GL 000104"}); c.ReplacedByCertificateNo == nil ||
		c.GetReplacedByCertificateNo() != "GL 000104" {
		t.Fatalf("%+v", c)
	}
	if c := certificate(ilis.Certificate{CertificateNo: "GL 000080", Status: "replaced"}); c.ReplacedByCertificateNo != nil {
		t.Fatalf("%+v", c)
	}
}
