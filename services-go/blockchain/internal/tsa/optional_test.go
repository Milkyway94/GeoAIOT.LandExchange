package tsa

import (
	"context"
	"errors"
	"testing"
	"time"
)

type countingTSA struct {
	fail  bool
	calls int
}

func (c *countingTSA) Stamp(context.Context, []byte) (Stamp, error) {
	c.calls++
	if c.fail {
		return Stamp{}, ErrUnavailable
	}
	return Stamp{Token: []byte{1}, Authority: "TSA", Time: time.Unix(0, 0)}, nil
}

func TestLinkStamperSkipsDuringCooldownThenRetries(t *testing.T) {
	now := time.Unix(1000, 0)
	c := &countingTSA{fail: true}
	l := &LinkStamper{TSA: c, Cooldown: 30 * time.Second, Now: func() time.Time { return now }}
	ctx := context.Background()
	if st, err := l.TryStamp(ctx, nil); st != nil || !errors.Is(err, ErrUnavailable) {
		t.Fatalf("TSA lỗi: không dấu, trả nguyên nhân: %v %v", st, err)
	}
	if st, err := l.TryStamp(ctx, nil); st != nil || err != nil || c.calls != 1 {
		t.Fatalf("trong thời gian bỏ qua không gọi TSA: %v %v %d", st, err, c.calls)
	}
	now = now.Add(31 * time.Second)
	c.fail = false
	if st, err := l.TryStamp(ctx, nil); st == nil || err != nil || c.calls != 2 {
		t.Fatalf("hết thời gian bỏ qua thì gọi lại và có dấu: %v %v %d", st, err, c.calls)
	}
	if st, _ := l.TryStamp(ctx, nil); st == nil || c.calls != 3 {
		t.Fatal("TSA đã trở lại: lần sau gọi bình thường")
	}
}

func TestLinkStamperCancelledContextDoesNotMarkDown(t *testing.T) {
	c := &countingTSA{fail: true}
	l := &LinkStamper{TSA: c, Cooldown: time.Hour}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	if st, _ := l.TryStamp(ctx, nil); st != nil {
		t.Fatal("không dấu")
	}
	c.fail = false
	if st, _ := l.TryStamp(context.Background(), nil); st == nil || c.calls != 2 {
		t.Fatal("huỷ ngữ cảnh không phải TSA ngừng")
	}
}
