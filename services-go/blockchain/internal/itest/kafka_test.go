//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"testing"
	"time"

	"github.com/twmb/franz-go/pkg/kgo"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/outbox"
)

// Đầu cuối qua Kafka: audit.entry_recorded (phát hai lần) → audit_log một dòng + mắt chuỗi; gom lô,
// ghi mốc lớp 1; hộp thư ra phát audit.anchor_confirmed khoá phân vùng theo anchor_id.
func TestKafkaIngestToAnchorConfirmed(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Minute)
	defer cancel()

	pc, err := kgo.NewClient(append(kafka.ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer pc.Close()
	producer, err := kafka.NewProducer(pc)
	if err != nil {
		t.Fatal(err)
	}
	since := time.Now()
	ev := event("kafka", "case_decision", "case_step_change", "batch")
	for range 2 {
		if err := producer.Publish(ctx, ev.AggregateID, ev); err != nil {
			t.Fatal(err)
		}
	}

	// Nhóm tiêu thụ riêng (đủ UUID, không cắt 8 ký tự đầu trùng nhau trong 65,5 giây), chỉ đọc bản ghi phát từ lúc
	// phép thử bắt đầu (G-09, task T4.29).
	service := "blockchain-service-itest-" + kafka.NewEventID()
	cc, err := kgo.NewClient(append(kafka.ConsumerOptions(brokers, service, ingest.Topic),
		kgo.ConsumeResetOffset(kgo.NewOffset().AfterMilli(since.UnixMilli())), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	defer cc.Close()
	consumer, err := kafka.NewConsumer(cc, kafka.ConsumerConfig{Service: service, Handler: e.handler.Handle,
		Dedup: ingest.Dedup{Store: e.st}, Logger: discard()})
	if err != nil {
		t.Fatal(err)
	}
	rctx, stop := context.WithCancel(ctx)
	done := make(chan error, 1)
	go func() { done <- consumer.Run(rctx) }()
	for queryInt(t, `SELECT count(*) FROM blockchain.audit_log`) == 0 && ctx.Err() == nil {
		time.Sleep(200 * time.Millisecond)
	}
	time.Sleep(time.Second) // cho bản phát lặp kịp đến
	stop()
	if err := <-done; err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log`); n != 1 {
		t.Fatalf("sự kiện phát lặp chỉ ghi một dòng, được %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain`); n != 1 {
		t.Fatal("phải có một mắt chuỗi")
	}

	if _, err := e.worker.BuildOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	relay := &outbox.Relay{Store: e.st, Publisher: producer, Interval: time.Hour, BatchSize: 10, Logger: discard()}
	if n, err := relay.RunOnce(ctx); err != nil || n != 1 {
		t.Fatalf("hộp thư ra: %d %v", n, err)
	}

	topic := kafka.TopicForEvent("audit.anchor_confirmed")
	rc, err := kgo.NewClient(kgo.SeedBrokers(brokers...), kgo.ConsumeTopics(topic),
		kgo.ConsumeResetOffset(kgo.NewOffset().AtStart()))
	if err != nil {
		t.Fatal(err)
	}
	defer rc.Close()
	var anchorID string
	_ = adminPool.QueryRow(ctx, `SELECT id::text FROM blockchain.blockchain_anchor`).Scan(&anchorID)
	for ctx.Err() == nil {
		var got *kafka.Envelope
		var key string
		rc.PollFetches(ctx).EachRecord(func(r *kgo.Record) {
			var env kafka.Envelope
			if json.Unmarshal(r.Value, &env) == nil && env.EventName == "audit.anchor_confirmed" {
				got, key = &env, string(r.Key)
			}
		})
		if got == nil {
			continue
		}
		var p map[string]any
		_ = json.Unmarshal(got.Payload, &p)
		if key != anchorID || p["anchor_id"] != anchorID || p["network"] != "local_hash_chain" || p["tx_hash"] != nil {
			t.Fatalf("audit.anchor_confirmed sai: key %s payload %v", key, p)
		}
		return
	}
	t.Fatal("không nhận được audit.anchor_confirmed")
}
