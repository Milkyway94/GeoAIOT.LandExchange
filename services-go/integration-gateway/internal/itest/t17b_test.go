//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"github.com/redis/go-redis/v9"
	"github.com/santhosh-tekuri/jsonschema/v6"
	"github.com/twmb/franz-go/pkg/kgo"

	"gddd-cantho/libs/go/dedup"
	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/lockconsumer"
	"gddd-cantho/services-go/integration-gateway/internal/outbox"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// Hai thửa chưa có trên sàn (parcel_id NULL) cùng mã lỗi tạo hai dòng riêng theo chỉ mục
// uq_sync_error_target mới (V005); cùng thửa gặp lại thì gom.
func TestQueueErrorSeparatesParcelsNotOnPlatform(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx := context.Background()
	q := func(ilisID string) store.QueuedError {
		r, err := e.store.QueueError(ctx, store.ErrorInput{Endpoint: "ilis", Code: "e_addr_unresolved",
			Message: "Chưa giải được phường, xã", IlisParcelID: ilisID, TargetLabel: ilisID, At: time.Now(),
			AdminUnitCandidateCodes: []string{"92TA", " ", "92XB", "92TA"}})
		if err != nil {
			t.Fatal(err)
		}
		return r
	}
	a, b, a2 := q("ILIS-GL-100001"), q("ILIS-GL-100002"), q("ILIS-GL-100001")
	if !a.New || !b.New || a.ID == b.ID {
		t.Fatalf("hai thửa phải hai dòng: %+v %+v", a, b)
	}
	if a2.New || a2.ID != a.ID || a2.Occurrences != 2 {
		t.Fatalf("cùng thửa phải gom: %+v", a2)
	}
	got := queryStrings(t, `SELECT ilis_parcel_id || ':' || COALESCE(parcel_id::text, 'null') || ':' || occurrence_count
		FROM land_parcel.sync_error_queue ORDER BY ilis_parcel_id`)
	if joined(got) != "ILIS-GL-100001:null:2,ILIS-GL-100002:null:1" {
		t.Fatal(got)
	}
	// Phạm vi ghi vào cột (land_parcel V008), không vào platform_value.
	got = queryStrings(t, `SELECT DISTINCT COALESCE(admin_unit_code, 'null') || ':' || admin_unit_candidate_codes::text || ':' ||
		(platform_value ? 'admin_unit_code')::text FROM land_parcel.sync_error_queue`)
	if joined(got) != "null:{92TA,92XB}:false" {
		t.Fatal(got)
	}
	if _, err := e.store.QueueError(ctx, store.ErrorInput{Endpoint: "ilis", Code: "e_area_diff", Message: "Lệch diện tích",
		ParcelID: "0193b8a4-7c1e-7d2a-9f3b-0000000000c1", IlisParcelID: "ILIS-GL-100003", AdminUnitCode: "92TA",
		At: time.Now()}); err != nil {
		t.Fatal(err)
	}
	got = queryStrings(t, `SELECT admin_unit_code || ':' || admin_unit_candidate_codes::text FROM land_parcel.sync_error_queue
		WHERE error_code = 'e_area_diff'`)
	if joined(got) != "92TA:{}" {
		t.Fatal(got)
	}
}

// Mọi ilis.parcel_snapshot_synced trong hộp thư ra sau một phiên đồng bộ khớp chính tệp schema
// hợp đồng và không chứa họ tên, số định danh dạng rõ.
func TestSnapshotOutboxMatchesSchema(t *testing.T) {
	e := newEnv(t, "normal", "")
	res := e.runFull(t)
	path, err := filepath.Abs(filepath.Join(repoRoot, "contracts", "events", "schemas", "ilis.parcel_snapshot_synced.v1.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	sch, err := c.Compile(path)
	if err != nil {
		t.Fatal(err)
	}
	var snaps []events.Outbox
	if _, err := e.store.RelayBatch(context.Background(), 1000, func(_ context.Context, ev events.Outbox) error {
		if ev.EventName == events.IlisParcelSnapshotSynced {
			snaps = append(snaps, ev)
		}
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	if len(snaps) != res.RecordsRead-res.RecordsError || len(snaps) == 0 {
		t.Fatalf("muốn %d ảnh dữ liệu, được %d", res.RecordsRead-res.RecordsError, len(snaps))
	}
	jobID := queryStrings(t, `SELECT id::text FROM land_parcel.sync_job`)[0]
	for _, ev := range snaps {
		raw, err := json.Marshal(outbox.ToEnvelope(ev))
		if err != nil {
			t.Fatal(err)
		}
		doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
		if err != nil {
			t.Fatal(err)
		}
		if err := sch.Validate(doc); err != nil {
			t.Fatalf("không khớp schema: %v\n%s", err, raw)
		}
		var p events.Snapshot
		if err := json.Unmarshal(ev.Payload, &p); err != nil {
			t.Fatal(err)
		}
		if p.SyncJobID == nil || *p.SyncJobID != jobID || p.ParcelID == nil || *p.ParcelID != lpFake.idOf(p.IlisParcelID) {
			t.Fatalf("%s: thiếu sync_job_id hoặc parcel_id", p.IlisParcelID)
		}
		for _, plain := range []string{"9990000", "Văn A (giả lập)", "full_name", "national_id\""} {
			if strings.Contains(string(ev.Payload), plain) {
				t.Fatalf("payload lộ %q: %s", plain, ev.Payload)
			}
		}
	}
}

// parcel.locked trên Kafka đặt locked_parcel = true; sự kiện trùng event_id chỉ xử lý một lần
// (Redis dedup); sự kiện không có bản ghi khớp vào dead letter.
func TestParcelLockedConsumer(t *testing.T) {
	e := newEnv(t, "normal", "")
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Minute)
	defer cancel()
	parcelID := events.NewID()
	q, err := e.store.QueueError(ctx, store.ErrorInput{Endpoint: "ilis", Code: "e_mismatch_owner", Message: "Lệch chủ sử dụng",
		ParcelID: parcelID, IlisParcelID: "ILIS-GL-200001", At: time.Now()})
	if err != nil {
		t.Fatal(err)
	}

	pc, err := kgo.NewClient(append(kafka.ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer pc.Close()
	producer, err := kafka.NewProducer(pc)
	if err != nil {
		t.Fatal(err)
	}
	locked := func(eventID, syncErrorID string) kafka.Envelope {
		raw, _ := json.Marshal(map[string]any{"parcel_id": parcelID, "sync_status": "mismatched_owner", "sync_error_id": syncErrorID})
		return kafka.Envelope{EventID: eventID, EventName: lockconsumer.EventName, EventVersion: 1, OccurredAt: time.Now(),
			AggregateType: "land_parcel", AggregateID: parcelID,
			Actor: kafka.Actor{Kind: kafka.ActorSystem, Label: "land-parcel-service"}, Payload: raw}
	}
	dup := locked(events.NewID(), q.ID)
	orphan := locked(events.NewID(), events.NewID())
	for _, env := range []kafka.Envelope{dup, dup, orphan} {
		if err := producer.Publish(ctx, parcelID, env); err != nil {
			t.Fatal(err)
		}
	}

	service := "integration-gateway-itest-" + events.NewID()[:8]
	opts, err := redis.ParseURL(redisURL)
	if err != nil {
		t.Fatal(err)
	}
	rc := redis.NewClient(opts)
	defer func() { _ = rc.Close() }()
	dd, err := dedup.NewRedis(rc, service)
	if err != nil {
		t.Fatal(err)
	}
	cc, err := kgo.NewClient(append(kafka.ConsumerOptions(brokers, service, lockconsumer.Topic),
		kgo.ConsumeResetOffset(kgo.NewOffset().AtStart()), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer cc.Close()
	h := &lockconsumer.Handler{Store: e.store, Logger: discard()}
	var calls atomic.Int32
	consumer, err := kafka.NewConsumer(cc, kafka.ConsumerConfig{Service: service, Dedup: dd, Logger: discard(), MaxRetries: 1,
		Handler: func(ctx context.Context, env kafka.Envelope) error {
			if env.EventID == dup.EventID {
				calls.Add(1)
			}
			return h.Handle(ctx, env)
		}})
	if err != nil {
		t.Fatal(err)
	}
	rctx, stop := context.WithCancel(ctx)
	done := make(chan error, 1)
	go func() { done <- consumer.Run(rctx) }()

	dc, err := kgo.NewClient(kgo.SeedBrokers(brokers...), kgo.ConsumeTopics(kafka.DeadLetterTopic(service)),
		kgo.ConsumeResetOffset(kgo.NewOffset().AtStart()), kgo.AllowAutoTopicCreation())
	if err != nil {
		t.Fatal(err)
	}
	defer dc.Close()
	var dlt []string
	for len(dlt) == 0 && ctx.Err() == nil {
		pctx, pcancel := context.WithTimeout(ctx, 2*time.Second)
		dc.PollFetches(pctx).EachRecord(func(r *kgo.Record) {
			var env kafka.Envelope
			if json.Unmarshal(r.Value, &env) == nil {
				dlt = append(dlt, env.EventID)
			}
		})
		pcancel()
	}
	stop()
	if err := <-done; err != nil {
		t.Fatal(err)
	}
	if len(dlt) != 1 || dlt[0] != orphan.EventID {
		t.Fatalf("dead letter muốn %s, được %v", orphan.EventID, dlt)
	}
	if v := queryStrings(t, `SELECT locked_parcel::text || ':' || version FROM land_parcel.sync_error_queue WHERE id = $1`, q.ID); joined(v) != "true:2" {
		t.Fatalf("locked_parcel: %v", v)
	}
	if n := calls.Load(); n != 1 {
		t.Fatalf("sự kiện trùng event_id phải xử lý đúng một lần, được %d", n)
	}
	if seen, err := dd.Seen(context.Background(), dup.EventID); err != nil || !seen {
		t.Fatal("khoá khử trùng phải ghi trên Redis", err)
	}
}
