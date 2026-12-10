//go:build integration

package dedup

import (
	"context"
	"testing"
	"time"

	"github.com/redis/go-redis/v9"
	tcredis "github.com/testcontainers/testcontainers-go/modules/redis"

	"github.com/testcontainers/testcontainers-go"
)

func TestRedisStore(t *testing.T) {
	ctx := context.Background()
	ctr, err := tcredis.Run(ctx, "redis:7-alpine")
	testcontainers.CleanupContainer(t, ctr)
	if err != nil {
		t.Fatal(err)
	}
	uri, err := ctr.ConnectionString(ctx)
	if err != nil {
		t.Fatal(err)
	}
	opts, err := redis.ParseURL(uri)
	if err != nil {
		t.Fatal(err)
	}
	client := redis.NewClient(opts)
	t.Cleanup(func() { _ = client.Close() })

	a, _ := NewRedis(client, "notification-service")
	b, _ := NewRedis(client, "reporting-service")
	if seen, err := a.Seen(ctx, "e1"); err != nil || seen {
		t.Fatalf("khoá mới: %v %v", seen, err)
	}
	if err := a.MarkDone(ctx, "e1"); err != nil {
		t.Fatal(err)
	}
	if seen, _ := a.Seen(ctx, "e1"); !seen {
		t.Fatal("phải thấy sau MarkDone")
	}
	if seen, _ := b.Seen(ctx, "e1"); seen {
		t.Fatal("service khác không được khử trùng chung")
	}
	ttl, err := client.TTL(ctx, "gddd:dedup:notification-service:e1").Result()
	if err != nil || ttl <= 23*time.Hour || ttl > 24*time.Hour {
		t.Fatalf("TTL phải 24 giờ, được %v %v", ttl, err)
	}
}
