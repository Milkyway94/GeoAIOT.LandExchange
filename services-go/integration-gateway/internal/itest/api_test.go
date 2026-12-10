//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/twmb/franz-go/pkg/kgo"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/grpc/status"

	igv1 "gddd-cantho/libs/go/gen/proto/gddd/integrationgateway/v1"
	"gddd-cantho/libs/go/grpcserver"
	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/integration-gateway/internal/grpcapi"
	"gddd-cantho/services-go/integration-gateway/internal/outbox"
	"gddd-cantho/services-go/integration-gateway/internal/webhook"
)

func snapshotClient(t *testing.T, e *env) igv1.IlisServiceClient {
	t.Helper()
	gs, err := grpcserver.New(grpcserver.Options{Logger: discard(), Environment: "dev"})
	if err != nil {
		t.Fatal(err)
	}
	igv1.RegisterIlisServiceServer(gs.GRPC(), &grpcapi.Server{Ilis: e.client, Catalog: e.reader, Pepper: pepper, Logger: discard()})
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

func byID(id string) *igv1.GetIlisParcelSnapshotRequest {
	return &igv1.GetIlisParcelSnapshotRequest{ParcelKey: &igv1.GetIlisParcelSnapshotRequest_IlisParcelId{IlisParcelId: id}}
}

func TestGRPCSnapshot(t *testing.T) {
	e := newEnv(t, "normal", "")
	c := snapshotClient(t, e)
	ctx := context.Background()
	// 000004: địa chỉ cũ 92L01 sáp nhập trọn vào 92TA.
	r, err := c.GetIlisParcelSnapshot(ctx, byID("ILIS-GL-000004"))
	if err != nil {
		t.Fatal(err)
	}
	if r.GetParcel().GetAdminUnitCode() != "92TA" || len(r.GetLandUsers()) == 0 || len(r.GetLandUsers()[0].GetNationalIdHash()) != 32 {
		t.Fatalf("%+v", r)
	}
	// 000005: mã cũ 92L02 tách hai nơi, không tự chọn đơn vị.
	r, err = c.GetIlisParcelSnapshot(ctx, byID("ILIS-GL-000005"))
	if err != nil {
		t.Fatal(err)
	}
	if r.GetParcel().AdminUnitCode != nil {
		t.Fatalf("không được tự chọn đơn vị: %v", r.GetParcel().GetAdminUnitCode())
	}
	loc := &igv1.GetIlisParcelSnapshotRequest{ParcelKey: &igv1.GetIlisParcelSnapshotRequest_Location{
		Location: &igv1.IlisParcelLocation{AdminUnitCode: "92TA", MapSheetNo: "25", ParcelNo: "148"}}}
	if r, err = c.GetIlisParcelSnapshot(ctx, loc); err != nil || r.GetParcel().GetIlisParcelId() != "ILIS-GL-000001" {
		t.Fatal(err, r)
	}
	if _, err := c.GetIlisParcelSnapshot(ctx, byID("ILIS-GL-999999")); status.Code(err) != codes.NotFound {
		t.Fatal(err)
	}
	if _, err := c.GetIlisParcelSnapshot(ctx, &igv1.GetIlisParcelSnapshotRequest{}); status.Code(err) != codes.InvalidArgument {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_call_log WHERE correlated_sync_job_id IS NULL`); n < 4 {
		t.Fatalf("mọi lời gọi qua gRPC cũng phải vào nhật ký: %d", n)
	}
	assertCallLogMasked(t)
}

func TestGRPCSnapshotUnavailable(t *testing.T) {
	e := newEnv(t, "http_503", "")
	c := snapshotClient(t, e)
	if _, err := c.GetIlisParcelSnapshot(context.Background(), byID("ILIS-GL-000001")); status.Code(err) != codes.Unavailable {
		t.Fatal(err)
	}
	e = newEnv(t, "http_401", "")
	c = snapshotClient(t, e)
	if _, err := c.GetIlisParcelSnapshot(context.Background(), byID("ILIS-GL-000001")); status.Code(err) != codes.Unavailable {
		t.Fatal(err)
	}
}

// Kịch bản slow: độ trễ vượt 1.000 ms thì đầu nối chuyển degraded và phát integration.degraded.
func TestSlowMarksDegraded(t *testing.T) {
	e := newEnvTimeout(t, "slow", "", 3*time.Second)
	if _, err := e.client.GetParcel(context.Background(), "ILIS-GL-000001"); err != nil {
		t.Fatal(err)
	}
	if s := queryStrings(t, `SELECT status::text FROM land_parcel.integration_endpoint WHERE code = 'ilis'`); s[0] != "degraded" {
		t.Fatal(s)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'integration.degraded'
		AND payload->>'endpoint_code' = 'ilis'`); n != 1 {
		t.Fatal(n)
	}
}

func TestWebhook(t *testing.T) {
	e := newEnv(t, "normal", "")
	h := &webhook.Handler{Token: "ma-webhook-kiem-thu", Sync: e.syncer, Audit: e.store, Ready: e.store.Ping, Logger: discard()}
	srv := httptest.NewServer(h.Routes())
	defer srv.Close()
	post := func(token string) int {
		req, _ := http.NewRequest(http.MethodPost, srv.URL+"/api/v1/webhooks/ilis", strings.NewReader(`{"ilis_parcel_id":"ILIS-GL-000001"}`))
		req.Header.Set("Authorization", "Bearer "+token)
		resp, err := http.DefaultClient.Do(req)
		if err != nil {
			t.Fatal(err)
		}
		_ = resp.Body.Close()
		return resp.StatusCode
	}
	if c := post("sai"); c != http.StatusUnauthorized {
		t.Fatal(c)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'audit.entry_recorded'
		AND payload->>'action_code' = 'webhook.signature_invalid'`); n != 1 {
		t.Fatal("webhook sai chữ ký phải vào nhật ký kiểm toán")
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_job`); n != 0 {
		t.Fatal("không xếp phiên khi sai chữ ký")
	}
	if c := post("ma-webhook-kiem-thu"); c != http.StatusCreated {
		t.Fatal(c)
	}
	if c := post("ma-webhook-kiem-thu"); c != http.StatusCreated {
		t.Fatal(c)
	}
	if v := queryStrings(t, `SELECT job_type::text || '/' || trigger_kind::text || '/' || status::text FROM land_parcel.sync_job`); joined(v) != "ilis_delta/event/queued" {
		t.Fatalf("hai thông báo liền nhau chỉ một phiên chờ: %v", v)
	}
	if ran, res, err := e.syncer.RunNext(context.Background()); err != nil || !ran || res.Status != "partial" {
		t.Fatalf("%v %v %+v", ran, err, res)
	}
}

// Hộp thư ra chuyển sang Kafka đúng topic và khoá phân vùng theo catalog.
func TestOutboxRelayToKafka(t *testing.T) {
	e := newEnv(t, "normal", "")
	e.runFull(t)
	ctx, cancel := context.WithTimeout(context.Background(), 90*time.Second)
	defer cancel()
	cl, err := kgo.NewClient(append(kafka.ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer cl.Close()
	producer, err := kafka.NewProducer(cl)
	if err != nil {
		t.Fatal(err)
	}
	relay := &outbox.Relay{Store: e.store, Publisher: producer, BatchSize: 100, Logger: discard()}
	n, err := relay.RunOnce(ctx)
	if err != nil || n != 6 {
		t.Fatalf("phát %d, %v", n, err)
	}
	if left := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE published_at IS NULL`); left != 0 {
		t.Fatal(left)
	}
	consumer, err := kgo.NewClient(kgo.SeedBrokers(brokers...),
		kgo.ConsumeTopics("gddd.domain.sync", "gddd.domain.audit"), kgo.ConsumeResetOffset(kgo.NewOffset().AtStart()))
	if err != nil {
		t.Fatal(err)
	}
	defer consumer.Close()
	got := map[string]int{}
	jobID := queryStrings(t, `SELECT id::text FROM land_parcel.sync_job`)[0]
	for total := 0; total < 6 && ctx.Err() == nil; {
		fs := consumer.PollFetches(ctx)
		fs.EachRecord(func(r *kgo.Record) {
			var env kafka.Envelope
			if err := json.Unmarshal(r.Value, &env); err != nil {
				t.Error(err)
				return
			}
			got[r.Topic+"/"+env.EventName]++
			total++
			if (env.EventName == "sync.started" || env.EventName == "sync.completed") && string(r.Key) != jobID {
				t.Errorf("khoá phân vùng %s sai: %s", env.EventName, r.Key)
			}
			if env.Actor.Kind != kafka.ActorSystem {
				t.Errorf("actor %s", env.Actor.Kind)
			}
		})
	}
	want := map[string]int{"gddd.domain.sync/sync.started": 1, "gddd.domain.sync/sync.completed": 1,
		"gddd.domain.sync/sync.error_queued": 2, "gddd.domain.audit/audit.entry_recorded": 2}
	for k, v := range want {
		if got[k] != v {
			t.Fatalf("muốn %v, được %v", want, got)
		}
	}
}
