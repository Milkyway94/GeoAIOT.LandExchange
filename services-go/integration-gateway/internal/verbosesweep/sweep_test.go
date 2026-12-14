package verbosesweep

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"sync/atomic"
	"testing"
	"time"
)

type fakeExpirer struct {
	calls atomic.Int32
	err   error
}

func (f *fakeExpirer) ExpireVerboseWindows(context.Context, time.Time) (int, error) {
	f.calls.Add(1)
	return 1, f.err
}

func TestSweeperRunsUntilCancelled(t *testing.T) {
	f := &fakeExpirer{}
	s := &Sweeper{Store: f, Interval: 5 * time.Millisecond, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan error, 1)
	go func() { done <- s.Run(ctx) }()
	deadline := time.Now().Add(2 * time.Second)
	for f.calls.Load() < 3 && time.Now().Before(deadline) {
		time.Sleep(time.Millisecond)
	}
	cancel()
	if err := <-done; err != nil || f.calls.Load() < 3 {
		t.Fatalf("phải quét lặp đến khi huỷ: %v, %d lần", err, f.calls.Load())
	}
}

func TestSweeperOnceReturnsError(t *testing.T) {
	f := &fakeExpirer{err: errors.New("hỏng")}
	s := &Sweeper{Store: f, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
	if err := s.Once(context.Background()); err == nil {
		t.Fatal("lỗi kho phải trả về")
	}
}
