package grpcapi

import (
	"context"
	"errors"
	"strings"
	"testing"
	"time"

	"google.golang.org/grpc/codes"
	"google.golang.org/protobuf/proto"

	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

type fakeQueue struct {
	got []store.ReconcileInput
	res store.ReconcileResult
	err error
}

func (f *fakeQueue) QueueReconcileRequest(_ context.Context, in store.ReconcileInput) (store.ReconcileResult, error) {
	f.got = append(f.got, in)
	return f.res, f.err
}

type fakeEndpoints struct {
	ep  store.EndpointInfo
	err error
}

func (f fakeEndpoints) Endpoint(context.Context, string) (store.EndpointInfo, error) {
	return f.ep, f.err
}

type fakeBreaker ilis.CircuitState

func (f fakeBreaker) State() (ilis.CircuitState, time.Time) { return ilis.CircuitState(f), time.Time{} }

const (
	reqID     = "0193a000-0000-7000-8000-000000000001"
	citizenID = "0193a000-0000-7000-8000-0000000000c1"
)

func validReq() *igv1.QueueReconcileRequestRequest {
	return &igv1.QueueReconcileRequestRequest{RequestId: reqID, CitizenId: citizenID,
		PayloadSha256: make([]byte, 32), CertificateNo: " GL 000101 ", MapSheetNo: proto.String("31"),
		AdminUnitCode: proto.String("92TA"), Note: proto.String("địa chỉ cũ")}
}

func TestQueueReconcileRequestValidation(t *testing.T) {
	cases := map[string]func(r *igv1.QueueReconcileRequestRequest){
		"request_id sai dạng":    func(r *igv1.QueueReconcileRequestRequest) { r.RequestId = "abc" },
		"citizen_id rỗng":        func(r *igv1.QueueReconcileRequestRequest) { r.CitizenId = "" },
		"băm 31 byte":            func(r *igv1.QueueReconcileRequestRequest) { r.PayloadSha256 = make([]byte, 31) },
		"băm rỗng":               func(r *igv1.QueueReconcileRequestRequest) { r.PayloadSha256 = nil },
		"thiếu số GCN":           func(r *igv1.QueueReconcileRequestRequest) { r.CertificateNo = "  " },
		"ghi chú quá 1000":       func(r *igv1.QueueReconcileRequestRequest) { r.Note = proto.String(strings.Repeat("ạ", 1001)) },
		"mã phường xã rỗng khai": func(r *igv1.QueueReconcileRequestRequest) { r.AdminUnitCode = proto.String(" ") },
	}
	for name, mutate := range cases {
		t.Run(name, func(t *testing.T) {
			q := &fakeQueue{}
			s := srv(nil)
			s.Reconcile = q
			r := validReq()
			mutate(r)
			_, err := s.QueueReconcileRequest(context.Background(), r)
			code, reason, _, _ := errorClassOf(t, err)
			if code != codes.InvalidArgument || reason != "VALIDATION_FAILED" || len(q.got) != 0 {
				t.Fatalf("%v %s %d", code, reason, len(q.got))
			}
		})
	}
}

func TestQueueReconcileRequestOK(t *testing.T) {
	at := time.Date(2026, 12, 13, 8, 0, 0, 0, time.UTC)
	q := &fakeQueue{res: store.ReconcileResult{SyncErrorID: "id-1", Status: "open", Created: true}}
	s := srv(nil)
	s.Reconcile, s.Now = q, func() time.Time { return at }
	r := validReq()
	r.RequestId = strings.ToUpper(reqID)
	resp, err := s.QueueReconcileRequest(context.Background(), r)
	if err != nil {
		t.Fatal(err)
	}
	if resp.GetRequestId() != reqID || resp.GetSyncErrorId() != "id-1" || !resp.GetCreated() ||
		resp.GetStatus() != lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_OPEN {
		t.Fatalf("%+v", resp)
	}
	in := q.got[0]
	if in.RequestID != reqID || in.CitizenID != citizenID || in.CertificateNo != "GL 000101" || in.Endpoint != "ilis" ||
		in.MapSheetNo != "31" || in.ParcelNo != "" || in.AdminUnitCode != "92TA" || !in.At.Equal(at) {
		t.Fatalf("%+v", in)
	}
}

func TestQueueReconcileRequestErrors(t *testing.T) {
	s := srv(nil)
	s.Reconcile = &fakeQueue{err: store.ErrReconcileKeyReused}
	_, err := s.QueueReconcileRequest(context.Background(), validReq())
	if code, reason, _, _ := errorClassOf(t, err); code != codes.AlreadyExists || reason != "IDEMPOTENCY_KEY_REUSED" {
		t.Fatalf("%v %s", code, reason)
	}
	s.Reconcile = &fakeQueue{err: errors.New("mất kết nối")}
	_, err = s.QueueReconcileRequest(context.Background(), validReq())
	if code, reason, _, _ := errorClassOf(t, err); code != codes.Unavailable || reason != "" {
		t.Fatalf("lỗi CSDL phải là UNAVAILABLE không ErrorInfo: %v %s", code, reason)
	}
	s.Reconcile = &fakeQueue{res: store.ReconcileResult{SyncErrorID: "x", Status: "lạ"}}
	if _, err = s.QueueReconcileRequest(context.Background(), validReq()); err == nil {
		t.Fatal("trạng thái ngoài miền giá trị phải lỗi")
	}
}

func TestGetIlisAvailability(t *testing.T) {
	last := time.Date(2026, 12, 12, 1, 0, 0, 0, time.UTC)
	cases := []struct {
		name    string
		ep      store.EndpointInfo
		breaker CircuitReader
		want    bool
	}{
		{"healthy đóng", store.EndpointInfo{Status: "healthy", CircuitState: "closed", LastSuccessAt: &last}, nil, true},
		{"degraded nửa mở", store.EndpointInfo{Status: "degraded", CircuitState: "half_open"}, fakeBreaker(ilis.CircuitHalfOpen), true},
		{"CSDL mở", store.EndpointInfo{Status: "healthy", CircuitState: "open"}, fakeBreaker(ilis.CircuitClosed), false},
		{"tiến trình mở", store.EndpointInfo{Status: "healthy", CircuitState: "closed"}, fakeBreaker(ilis.CircuitOpen), false},
		{"down", store.EndpointInfo{Status: "down", CircuitState: "closed"}, nil, false},
		{"not_connected", store.EndpointInfo{Status: "not_connected", CircuitState: "closed"}, nil, false},
		{"giá trị lạ connected", store.EndpointInfo{Status: "connected", CircuitState: "closed"}, nil, false},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			s := srv(nil)
			s.Endpoints, s.Breaker = fakeEndpoints{ep: tc.ep}, tc.breaker
			resp, err := s.GetIlisAvailability(context.Background(), &igv1.GetIlisAvailabilityRequest{})
			if err != nil {
				t.Fatal(err)
			}
			if resp.GetAvailable() != tc.want {
				t.Fatalf("available = %v", resp.GetAvailable())
			}
			if (tc.ep.LastSuccessAt != nil) != (resp.LastSuccessAt != nil) ||
				(resp.LastSuccessAt != nil && !resp.GetLastSuccessAt().AsTime().Equal(last)) {
				t.Fatalf("last_success_at sai: %v", resp.GetLastSuccessAt())
			}
		})
	}
	s := srv(nil)
	s.Endpoints = fakeEndpoints{err: errors.New("mất kết nối")}
	_, err := s.GetIlisAvailability(context.Background(), &igv1.GetIlisAvailabilityRequest{})
	if code, _, _, _ := errorClassOf(t, err); code != codes.Unavailable {
		t.Fatalf("%v", code)
	}
}
