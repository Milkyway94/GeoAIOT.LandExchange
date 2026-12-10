package dedup

import (
	"context"
	"testing"
	"time"
)

func TestMemoryExpiresAfterTTL(t *testing.T) {
	m := NewMemory()
	now := time.Date(2026, 12, 10, 8, 0, 0, 0, time.UTC)
	m.now = func() time.Time { return now }
	ctx := context.Background()
	if seen, _ := m.Seen(ctx, "e1"); seen {
		t.Fatal("khoá mới không được coi là đã thấy")
	}
	_ = m.MarkDone(ctx, "e1")
	now = now.Add(23 * time.Hour)
	if seen, _ := m.Seen(ctx, "e1"); !seen {
		t.Fatal("trong 24 giờ phải coi là đã thấy")
	}
	now = now.Add(time.Hour)
	if seen, _ := m.Seen(ctx, "e1"); seen {
		t.Fatal("quá 24 giờ phải hết hạn")
	}
}

func TestNewRedisValidates(t *testing.T) {
	if _, err := NewRedis(nil, "x"); err == nil {
		t.Fatal("client nil phải lỗi")
	}
}
