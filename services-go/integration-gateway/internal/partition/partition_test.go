package partition

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"sync"
	"testing"
	"time"
)

type fakeEnsurer struct {
	mu     sync.Mutex
	calls  []int
	failAt int
}

func (f *fakeEnsurer) EnsureCallLogPartitions(_ context.Context, months int) (int, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.calls = append(f.calls, months)
	if len(f.calls) == f.failAt {
		return 0, errors.New("csdl không khả dụng")
	}
	return 1, nil
}

func (f *fakeEnsurer) count() int {
	f.mu.Lock()
	defer f.mu.Unlock()
	return len(f.calls)
}

func discard() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

func TestRunOnceDefaultsToThreeMonths(t *testing.T) {
	f := &fakeEnsurer{}
	m := &Maintainer{Store: f, Logger: discard()}
	if n, err := m.RunOnce(context.Background()); err != nil || n != 1 || f.calls[0] != DefaultMonthsAhead {
		t.Fatalf("%d %v %v", n, err, f.calls)
	}
}

// Run gọi ngay khi khởi động, chạy tiếp sau lỗi, dừng khi ctx huỷ.
func TestRunAtStartupAndPeriodically(t *testing.T) {
	f := &fakeEnsurer{failAt: 1}
	m := &Maintainer{Store: f, Interval: 5 * time.Millisecond, Logger: discard()}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan error, 1)
	go func() { done <- m.Run(ctx) }()
	deadline := time.Now().Add(5 * time.Second)
	for f.count() < 3 {
		if time.Now().After(deadline) {
			t.Fatalf("chỉ gọi %d lần", f.count())
		}
		time.Sleep(time.Millisecond)
	}
	cancel()
	if err := <-done; err != nil {
		t.Fatal(err)
	}
}
