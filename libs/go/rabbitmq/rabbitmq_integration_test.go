//go:build integration

package rabbitmq

import (
	"context"
	"errors"
	"sync"
	"testing"
	"time"

	amqp "github.com/rabbitmq/amqp091-go"
	"github.com/testcontainers/testcontainers-go"
	tcrabbit "github.com/testcontainers/testcontainers-go/modules/rabbitmq"

	"gddd-cantho/libs/go/dedup"
)

// Phiên bản RabbitMQ chưa ghi trong bảng 13.3; dùng dòng 4.1 (quorum queue có
// x-delivery-limit). Testcontainers chọn cổng máy chủ ngẫu nhiên và dọn container sau test.
const rabbitImage = "rabbitmq:4.1-management-alpine"

func TestRabbitPublishConsumeDeliveryLimitAndDLX(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 3*time.Minute)
	defer cancel()

	ctr, err := tcrabbit.Run(ctx, rabbitImage)
	testcontainers.CleanupContainer(t, ctr)
	if err != nil {
		t.Fatal(err)
	}
	url, err := ctr.AmqpURL(ctx)
	if err != nil {
		t.Fatal(err)
	}
	conn, err := amqp.Dial(url)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = conn.Close() })

	declCh, err := conn.Channel()
	if err != nil {
		t.Fatal(err)
	}
	if err := Declare(declCh, DefaultTopology()); err != nil {
		t.Fatal(err)
	}
	// Khai báo lặp lại phải an toàn.
	if err := Declare(declCh, DefaultTopology()); err != nil {
		t.Fatalf("khai báo lần hai: %v", err)
	}

	pubCh, err := conn.Channel()
	if err != nil {
		t.Fatal(err)
	}
	pub, err := NewPublisher(pubCh)
	if err != nil {
		t.Fatal(err)
	}
	const okID = "0193b8a4-7c1e-7d2a-9f3b-00000000000a"
	const failID = "0193b8a4-7c1e-7d2a-9f3b-00000000000b"
	for _, id := range []string{okID, okID, failID} { // okID phát hai lần: giao trùng
		if err := pub.Publish(ctx, "sms", Task{MessageID: id, Type: "notification.dispatch", Body: []byte(`{}`)}); err != nil {
			t.Fatal(err)
		}
	}
	err = pub.Publish(ctx, "fax", Task{MessageID: okID, Body: []byte(`{}`)})
	if !errors.Is(err, ErrUnroutable) {
		t.Fatalf("khoá không có hàng đợi phải trả ErrUnroutable, được %v", err)
	}

	var mu sync.Mutex
	calls := map[string]int{}
	lastAttempt := 0
	consCh, err := conn.Channel()
	if err != nil {
		t.Fatal(err)
	}
	consumer, err := NewConsumer(consCh, ConsumerConfig{
		Queue: "notification.dispatch.sms", Service: "notification-service", Dedup: dedup.NewMemory(),
		Handler: func(_ context.Context, d Delivery) error {
			mu.Lock()
			defer mu.Unlock()
			calls[d.MessageID]++
			if d.MessageID == failID {
				lastAttempt = d.Attempt
				return errors.New("kênh SMS lỗi")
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

	getCh, err := conn.Channel()
	if err != nil {
		t.Fatal(err)
	}
	var dead amqp.Delivery
	found := false
	for !found && ctx.Err() == nil {
		msg, ok, err := getCh.Get(DeadLetterQueue, true)
		if err != nil {
			t.Fatal(err)
		}
		if ok {
			dead, found = msg, true
			break
		}
		time.Sleep(200 * time.Millisecond)
	}
	if !found {
		t.Fatal("không thấy tác vụ trong gddd.tasks.dlq")
	}
	stop()
	if err := <-runErr; err != nil {
		t.Fatalf("Run trả lỗi: %v", err)
	}

	mu.Lock()
	defer mu.Unlock()
	if calls[okID] != 1 {
		t.Errorf("QT-E1: tác vụ giao trùng được xử lý %d lần", calls[okID])
	}
	if calls[failID] != DeliveryLimit+1 || lastAttempt != DeliveryLimit+1 {
		t.Errorf("giới hạn giao lại: handler chạy %d lần, lần cuối %d, muốn %d", calls[failID], lastAttempt, DeliveryLimit+1)
	}
	if dead.MessageId != failID || dead.RoutingKey != "sms" {
		t.Errorf("dead letter phải giữ message_id và khoá định tuyến gốc: %q %q", dead.MessageId, dead.RoutingKey)
	}
}
