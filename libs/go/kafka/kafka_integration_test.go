//go:build integration

package kafka

import (
	"context"
	"encoding/json"
	"errors"
	"sync"
	"testing"
	"time"

	"github.com/testcontainers/testcontainers-go"
	tckafka "github.com/testcontainers/testcontainers-go/modules/kafka"
	"github.com/twmb/franz-go/pkg/kgo"

	"gddd-cantho/libs/go/dedup"
	"gddd-cantho/libs/go/retry"
)

// confluent-local 7.7 mang Kafka 3.7 (bảng 13.3). Testcontainers tự chọn cổng máy chủ ngẫu
// nhiên; container bị dọn khi test kết thúc.
const kafkaImage = "confluentinc/confluent-local:7.7.1"

func TestKafkaPublishConsumeDedupAndDeadLetter(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Minute)
	defer cancel()

	ctr, err := tckafka.Run(ctx, kafkaImage, tckafka.WithClusterID("gddd-test"))
	testcontainers.CleanupContainer(t, ctr)
	if err != nil {
		t.Fatal(err)
	}
	brokers, err := ctr.Brokers(ctx)
	if err != nil {
		t.Fatal(err)
	}

	prodClient, err := kgo.NewClient(append(ProducerOptions(brokers), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(prodClient.Close)
	producer, err := NewProducer(prodClient)
	if err != nil {
		t.Fatal(err)
	}

	okEnv := validEnvelope()
	failEnv := validEnvelope()
	failEnv.EventID = "0193b8a4-7c1e-7d2a-9f3b-0000000000ff"
	for _, env := range []Envelope{okEnv, okEnv, failEnv} { // okEnv phát hai lần: giao trùng
		if err := producer.Publish(ctx, "case-1", env); err != nil {
			t.Fatal(err)
		}
	}

	var mu sync.Mutex
	calls := map[string]int{}
	consClient, err := kgo.NewClient(append(ConsumerOptions(brokers, "notification-service", TopicForEvent("case.submitted")),
		kgo.ConsumeResetOffset(kgo.NewOffset().AtStart()), kgo.AllowAutoTopicCreation())...)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(consClient.Close)
	consumer, err := NewConsumer(consClient, ConsumerConfig{
		Service: "notification-service",
		Dedup:   dedup.NewMemory(),
		Handler: func(_ context.Context, env Envelope) error {
			mu.Lock()
			calls[env.EventID]++
			mu.Unlock()
			if env.EventID == failEnv.EventID {
				return errors.New("kênh gửi lỗi")
			}
			return nil
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	runCtx, stop := context.WithCancel(ctx)
	runErr := make(chan error, 1)
	go func() { runErr <- consumer.Run(runCtx) }()

	dltClient, err := kgo.NewClient(kgo.SeedBrokers(brokers...),
		kgo.ConsumeTopics(DeadLetterTopic("notification-service")),
		kgo.ConsumeResetOffset(kgo.NewOffset().AtStart()))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(dltClient.Close)
	var dlt *kgo.Record
	for dlt == nil && ctx.Err() == nil {
		pollCtx, pc := context.WithTimeout(ctx, 5*time.Second)
		dltClient.PollFetches(pollCtx).EachRecord(func(r *kgo.Record) { dlt = r })
		pc()
	}
	if dlt == nil {
		t.Fatal("không thấy bản ghi dead letter")
	}

	stop()
	if err := <-runErr; err != nil {
		t.Fatalf("Run trả lỗi: %v", err)
	}

	mu.Lock()
	defer mu.Unlock()
	if calls[okEnv.EventID] != 1 {
		t.Errorf("QT-E1: sự kiện giao trùng được xử lý %d lần", calls[okEnv.EventID])
	}
	if calls[failEnv.EventID] != 1+retry.MaxRetries {
		t.Errorf("QT-E2: sự kiện lỗi được xử lý %d lần, muốn %d", calls[failEnv.EventID], 1+retry.MaxRetries)
	}
	if header(dlt, HeaderEventID) != failEnv.EventID || header(dlt, HeaderDLTTopic) != "gddd.domain.case" {
		t.Errorf("dead letter sai: %+v", dlt.Headers)
	}
	var back Envelope
	if err := json.Unmarshal(dlt.Value, &back); err != nil || back.EventID != failEnv.EventID {
		t.Errorf("dead letter phải giữ nguyên vỏ gốc: %v", err)
	}
}
