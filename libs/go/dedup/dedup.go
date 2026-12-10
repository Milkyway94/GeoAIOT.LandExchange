// Package dedup là kho khử trùng cho consumer Kafka và RabbitMQ.
//
// QT-E1 (docs/04 mục 4.2; contracts/events/catalog.yaml và rabbitmq.yaml, consumer_policy):
// mọi consumer chịu được việc nhận trùng cùng event_id, xử lý một lần theo event_id lưu trong
// Redis 24 giờ.
package dedup

import (
	"context"
	"errors"
	"fmt"
	"sync"
	"time"

	"github.com/redis/go-redis/v9"
)

// TTL là thời gian giữ khoá khử trùng: dedup_ttl_hours = 24 trong consumer_policy.
const TTL = 24 * time.Hour

// Store ghi nhận thông điệp đã xử lý xong. Khoá là event_id (dedup_key trong consumer_policy).
//
// Chỉ đánh dấu sau khi handler thành công: handler lỗi giữa chừng thì lần giao lại vẫn được
// xử lý. Vì vậy handler phải tự an toàn khi bị gọi lại sau một lần thất bại một phần (ví dụ
// ghi CSDL trong một giao dịch).
type Store interface {
	Seen(ctx context.Context, key string) (bool, error)
	MarkDone(ctx context.Context, key string) error
}

// Redis là Store trên Redis 7. Khoá có dạng gddd:dedup:<consumer>:<key>; consumer là tên
// service tiêu thụ (mỗi service một nhóm tiêu thụ, catalog.yaml consumer_group_pattern) để
// hai service cùng đọc một sự kiện không khử trùng lẫn nhau.
type Redis struct {
	client   redis.UniversalClient
	consumer string
	ttl      time.Duration
}

// NewRedis dựng kho Redis cho một service tiêu thụ.
func NewRedis(client redis.UniversalClient, consumer string) (*Redis, error) {
	if client == nil || consumer == "" {
		return nil, errors.New("dedup: cần client Redis và tên service tiêu thụ")
	}
	return &Redis{client: client, consumer: consumer, ttl: TTL}, nil
}

func (r *Redis) key(k string) string { return "gddd:dedup:" + r.consumer + ":" + k }

// Seen cho biết khoá đã được đánh dấu xử lý xong trong 24 giờ qua chưa.
func (r *Redis) Seen(ctx context.Context, key string) (bool, error) {
	n, err := r.client.Exists(ctx, r.key(key)).Result()
	if err != nil {
		return false, fmt.Errorf("dedup redis exists: %w", err)
	}
	return n == 1, nil
}

// MarkDone đánh dấu khoá đã xử lý xong, giữ 24 giờ.
func (r *Redis) MarkDone(ctx context.Context, key string) error {
	if err := r.client.Set(ctx, r.key(key), "1", r.ttl).Err(); err != nil {
		return fmt.Errorf("dedup redis set: %w", err)
	}
	return nil
}

// Memory là Store trong bộ nhớ, chỉ dùng cho kiểm thử.
type Memory struct {
	mu   sync.Mutex
	done map[string]time.Time
	now  func() time.Time
}

// NewMemory dựng kho trong bộ nhớ.
func NewMemory() *Memory {
	return &Memory{done: map[string]time.Time{}, now: time.Now}
}

// Seen như Redis.Seen, có tính hết hạn 24 giờ.
func (m *Memory) Seen(_ context.Context, key string) (bool, error) {
	m.mu.Lock()
	defer m.mu.Unlock()
	at, ok := m.done[key]
	return ok && m.now().Sub(at) < TTL, nil
}

// MarkDone như Redis.MarkDone.
func (m *Memory) MarkDone(_ context.Context, key string) error {
	m.mu.Lock()
	defer m.mu.Unlock()
	m.done[key] = m.now()
	return nil
}
