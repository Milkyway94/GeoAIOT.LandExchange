package retry

import (
	"context"
	"errors"
	"fmt"
	"testing"
	"time"
)

func TestPermanent(t *testing.T) {
	base := errors.New("sai schema")
	p := Permanent(base)
	if !IsPermanent(p) || !IsPermanent(fmt.Errorf("bọc: %w", p)) || !errors.Is(p, base) {
		t.Fatal("Permanent phải nhận ra được qua bọc và unwrap về lỗi gốc")
	}
	if IsPermanent(base) || Permanent(nil) != nil {
		t.Fatal("lỗi thường không phải permanent; Permanent(nil) phải nil")
	}
}

func TestWait(t *testing.T) {
	ctx := context.Background()
	if err := Wait(ctx, nil, 1); err != nil {
		t.Fatal(err)
	}
	start := time.Now()
	if err := Wait(ctx, func(int) time.Duration { return 20 * time.Millisecond }, 1); err != nil || time.Since(start) < 20*time.Millisecond {
		t.Fatalf("phải chờ đủ: %v", err)
	}
	cctx, cancel := context.WithCancel(ctx)
	cancel()
	if err := Wait(cctx, func(int) time.Duration { return time.Hour }, 1); !errors.Is(err, context.Canceled) {
		t.Fatalf("ctx huỷ phải trả lỗi: %v", err)
	}
}
