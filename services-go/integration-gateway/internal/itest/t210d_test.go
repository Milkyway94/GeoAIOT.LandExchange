//go:build integration

package itest

import (
	"bytes"
	"context"
	"crypto/sha256"
	"net"
	"sync"
	"testing"
	"time"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/proto"

	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	lpv1 "gddd-cantho/libs/go/gen/proto/gddd/landparcel/v1"
	"gddd-cantho/libs/go/grpcserver"
	"gddd-cantho/services-go/integration-gateway/internal/grpcapi"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// reconcileClient dựng IlisService như cmd/integration-gateway (Reconcile, Endpoints là store thật
// bằng svc_integration_gateway) với bộ ngắt mạch truyền vào.
func reconcileClient(t *testing.T, e *env, br *ilis.Breaker) igv1.IlisServiceClient {
	t.Helper()
	gs, err := grpcserver.New(grpcserver.Options{Logger: discard(), Environment: "dev"})
	if err != nil {
		t.Fatal(err)
	}
	igv1.RegisterIlisServiceServer(gs.GRPC(), &grpcapi.Server{Ilis: e.client, Catalog: e.reader, Pepper: pepper,
		Logger: discard(), Reconcile: e.store, Endpoints: e.store, Breaker: br, CallTimeout: 10 * time.Second})
	lis, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan struct{})
	go func() { _ = gs.Serve(ctx, lis, time.Second); close(done) }()
	t.Cleanup(func() { cancel(); <-done })
	conn, err := grpc.NewClient(lis.Addr().String(), grpc.WithTransportCredentials(insecure.NewCredentials()))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = conn.Close() })
	return igv1.NewIlisServiceClient(conn)
}

func reconcileReq(requestID, citizenID, body string) *igv1.QueueReconcileRequestRequest {
	sum := sha256.Sum256([]byte(body))
	return &igv1.QueueReconcileRequestRequest{RequestId: requestID, CitizenId: citizenID, PayloadSha256: sum[:],
		CertificateNo: "GL 000101", MapSheetNo: proto.String("31"), ParcelNo: proto.String("90"),
		AdminUnitCode: proto.String("92TA"), Note: proto.String("Địa chỉ cũ trên Giấy chứng nhận (giả lập).")}
}

const (
	reqA     = "0193a000-0000-7000-8000-0000000000a1"
	reqB     = "0193a000-0000-7000-8000-0000000000b1"
	reqC     = "0193a000-0000-7000-8000-0000000000c1"
	citizenA = "0193a000-0000-7000-8000-00000000c0a1"
	citizenB = "0193a000-0000-7000-8000-00000000c0b1"
)

// T2.10d, QT-P5: mỗi yêu cầu đối chiếu một mục, idempotent theo request_id + băm, khác băm thì
// ALREADY_EXISTS, cùng tồn tại với mục e_cert_not_found do bộ đồng bộ ghi.
func TestQueueReconcileRequest(t *testing.T) {
	e := newEnv(t, "normal", "")
	c := reconcileClient(t, e, nil)
	ctx := context.Background()

	// Mục e_cert_not_found của bộ đồng bộ (không có reconcile_request_id) không chặn yêu cầu của công dân.
	if _, err := e.store.QueueError(ctx, store.ErrorInput{Endpoint: "ilis", Code: "e_cert_not_found",
		Message: "giả lập", At: time.Now()}); err != nil {
		t.Fatal(err)
	}

	// Hai công dân, cùng thửa, cùng số Giấy chứng nhận: hai mục riêng.
	ra, err := c.QueueReconcileRequest(ctx, reconcileReq(reqA, citizenA, `{"a":1}`))
	if err != nil {
		t.Fatal(err)
	}
	rb, err := c.QueueReconcileRequest(ctx, reconcileReq(reqB, citizenB, `{"a":1}`))
	if err != nil {
		t.Fatal(err)
	}
	if !ra.GetCreated() || !rb.GetCreated() || ra.GetSyncErrorId() == rb.GetSyncErrorId() ||
		ra.GetRequestId() != reqA || ra.GetStatus() != lpv1.SyncErrorStatus_SYNC_ERROR_STATUS_OPEN {
		t.Fatalf("%+v %+v", ra, rb)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE reconcile_request_id IS NOT NULL`); n != 2 {
		t.Fatalf("cần hai mục riêng, có %d", n)
	}
	got := queryStrings(t, `SELECT requested_by_citizen_id::text || '|' || error_code::text || '|' || admin_unit_code || '|' ||
		octet_length(request_payload_sha256)::text || '|' || (platform_value->>'certificate_no')
		FROM land_parcel.sync_error_queue WHERE reconcile_request_id = $1`, reqA)
	if joined(got) != citizenA+"|e_cert_not_found|92TA|32|GL 000101" {
		t.Fatalf("%v", got)
	}
	outbox := func() int {
		return queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event
			WHERE event_name IN ('sync.error_queued', 'audit.entry_recorded')`)
	}
	before := outbox()

	// Gọi lại cùng request_id, cùng băm: trả mục cũ, không ghi gì thêm.
	again, err := c.QueueReconcileRequest(ctx, reconcileReq(reqA, citizenA, `{"a":1}`))
	if err != nil {
		t.Fatal(err)
	}
	if again.GetCreated() || again.GetSyncErrorId() != ra.GetSyncErrorId() || again.GetStatus() != ra.GetStatus() {
		t.Fatalf("%+v", again)
	}

	// Cùng request_id khác băm, hoặc khác công dân: ALREADY_EXISTS, không ghi gì.
	for _, r := range []*igv1.QueueReconcileRequestRequest{reconcileReq(reqA, citizenA, `{"a":2}`), reconcileReq(reqA, citizenB, `{"a":1}`)} {
		_, err = c.QueueReconcileRequest(ctx, r)
		st := status.Convert(err)
		if st.Code() != codes.AlreadyExists || reasonOf(st) != "IDEMPOTENCY_KEY_REUSED" {
			t.Fatalf("%v %s", st.Code(), reasonOf(st))
		}
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue`); n != 3 {
		t.Fatalf("số mục đổi: %d", n)
	}
	if n := outbox(); n != before {
		t.Fatalf("gọi lại không được ghi hộp thư ra: %d → %d", before, n)
	}
	var sum []byte
	if err := adminPool.QueryRow(ctx, `SELECT request_payload_sha256 FROM land_parcel.sync_error_queue
		WHERE reconcile_request_id = $1`, reqA).Scan(&sum); err != nil {
		t.Fatal(err)
	}
	if want := sha256.Sum256([]byte(`{"a":1}`)); !bytes.Equal(sum, want[:]) {
		t.Fatal("băm bị ghi đè")
	}

	// Gọi đồng thời cùng request_id: đúng một lời gọi tạo mục.
	var (
		wg      sync.WaitGroup
		mu      sync.Mutex
		created int
		ids     = map[string]bool{}
	)
	for range 6 {
		wg.Add(1)
		go func() {
			defer wg.Done()
			r, err := c.QueueReconcileRequest(ctx, reconcileReq(reqC, citizenA, `{"c":1}`))
			if err != nil {
				t.Error(err)
				return
			}
			mu.Lock()
			defer mu.Unlock()
			ids[r.GetSyncErrorId()] = true
			if r.GetCreated() {
				created++
			}
		}()
	}
	wg.Wait()
	if created != 1 || len(ids) != 1 {
		t.Fatalf("created=%d ids=%d", created, len(ids))
	}
}

func reasonOf(st *status.Status) string {
	for _, d := range st.Details() {
		if v, ok := d.(*errdetails.ErrorInfo); ok {
			return v.GetReason()
		}
	}
	return ""
}

// T2.10d, QT-P6: available theo status (healthy, degraded; CẦN CHỐT: T2.10d-ILIS-AVAILABLE-STATUS)
// và bộ ngắt mạch; last_success_at của đầu nối.
func TestGetIlisAvailability(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	last := time.Date(2026, 12, 12, 1, 2, 3, 0, time.UTC)
	if _, err := adminPool.Exec(ctx, `UPDATE land_parcel.integration_endpoint SET status = 'healthy',
		circuit_state = 'closed', last_success_at = $1 WHERE code = 'ilis'`, last); err != nil {
		t.Fatal(err)
	}
	br := ilis.NewBreaker(1, time.Hour, nil, e.mon.OnCircuitChange)
	c := reconcileClient(t, e, br)
	r, err := c.GetIlisAvailability(ctx, &igv1.GetIlisAvailabilityRequest{})
	if err != nil {
		t.Fatal(err)
	}
	if !r.GetAvailable() || !r.GetLastSuccessAt().AsTime().Equal(last) {
		t.Fatalf("%+v", r)
	}

	// Bộ ngắt mạch mở: available = false, circuit_state ghi xuống CSDL.
	br.Failure()
	r, err = c.GetIlisAvailability(ctx, &igv1.GetIlisAvailabilityRequest{})
	if err != nil {
		t.Fatal(err)
	}
	if r.GetAvailable() || !r.GetLastSuccessAt().AsTime().Equal(last) {
		t.Fatalf("%+v", r)
	}
	if got := queryStrings(t, `SELECT circuit_state FROM land_parcel.integration_endpoint WHERE code = 'ilis'`); joined(got) != "open" {
		t.Fatalf("circuit_state = %v", got)
	}

	// Bản khác của service (bộ ngắt mạch trong tiến trình đóng) vẫn thấy mở qua CSDL.
	other := reconcileClient(t, e, ilis.NewBreaker(1, time.Hour, nil, nil))
	if r, err = other.GetIlisAvailability(ctx, &igv1.GetIlisAvailabilityRequest{}); err != nil || r.GetAvailable() {
		t.Fatalf("%+v %v", r, err)
	}

	// Chưa kết nối: available = false, last_success_at rỗng khi chưa có.
	if _, err := adminPool.Exec(ctx, `UPDATE land_parcel.integration_endpoint SET status = 'not_connected',
		circuit_state = 'closed', last_success_at = NULL WHERE code = 'ilis'`); err != nil {
		t.Fatal(err)
	}
	if r, err = other.GetIlisAvailability(ctx, &igv1.GetIlisAvailabilityRequest{}); err != nil || r.GetAvailable() || r.LastSuccessAt != nil {
		t.Fatalf("%+v %v", r, err)
	}
}
