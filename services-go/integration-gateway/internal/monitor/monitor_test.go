package monitor

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"sync"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

type fakeDB struct {
	mu      sync.Mutex
	calls   []ilis.CallRecord
	updates []store.HealthUpdate
	failRec bool
}

func (f *fakeDB) RecordCall(_ context.Context, _ string, r ilis.CallRecord) error {
	f.mu.Lock()
	defer f.mu.Unlock()
	if f.failRec {
		return errors.New("db")
	}
	f.calls = append(f.calls, r)
	return nil
}

func (f *fakeDB) UpdateHealth(_ context.Context, h store.HealthUpdate) error {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.updates = append(f.updates, h)
	return nil
}

func TestMonitorTransitions(t *testing.T) {
	now := time.Date(2026, 12, 10, 8, 0, 0, 0, time.UTC)
	db := &fakeDB{}
	m := New("ilis", db, db, time.Second, "not_connected", ilis.CircuitClosed, slog.New(slog.NewTextHandler(io.Discard, nil)), func() time.Time { return now })
	ok := ilis.CallRecord{OccurredAt: now, Latency: 280 * time.Millisecond, ResultCode: "ok"}
	m.ObserveCall(context.Background(), ok)
	if st, _ := m.Status(); st != StatusHealthy || len(db.updates) != 1 || db.updates[0].EmitDegraded {
		t.Fatalf("%v %+v", st, db.updates)
	}
	// Kịch bản slow: p95 vượt 1.000 ms thì degraded và phát integration.degraded.
	m.ObserveCall(context.Background(), ilis.CallRecord{OccurredAt: now, Latency: 1500 * time.Millisecond, ResultCode: "ok"})
	if st, _ := m.Status(); st != StatusDegraded || !db.updates[1].EmitDegraded || *db.updates[1].AvgLatencyMs != 890 {
		t.Fatalf("%v %+v", st, db.updates)
	}
	// Ra khỏi cửa sổ 15 phút thì hồi phục.
	now = now.Add(20 * time.Minute)
	m.ObserveCall(context.Background(), ilis.CallRecord{OccurredAt: now, Latency: 100 * time.Millisecond, ResultCode: "ok"})
	if st, _ := m.Status(); st != StatusHealthy {
		t.Fatal(st)
	}
	// Tỷ lệ lỗi từ 1% trở lên là degraded.
	m.ObserveCall(context.Background(), ilis.CallRecord{OccurredAt: now, Latency: time.Millisecond, ResultCode: "http_503", ErrorClass: "unavailable"})
	if st, _ := m.Status(); st != StatusDegraded {
		t.Fatal(st)
	}
	// Bộ ngắt mạch mở: phát cảnh báo; mở quá 15 phút thì down.
	n := len(db.updates)
	m.OnCircuitChange(ilis.CircuitOpen)
	if !db.updates[n].EmitDegraded || db.updates[n].CircuitState != "open" {
		t.Fatalf("%+v", db.updates[n])
	}
	now = now.Add(16 * time.Minute)
	m.ObserveCall(context.Background(), ilis.CallRecord{OccurredAt: now, ResultCode: "circuit_open", ErrorClass: "unavailable"})
	if st, _ := m.Status(); st != StatusDown {
		t.Fatal(st)
	}
	if len(db.calls) != 5 {
		t.Fatalf("mọi lời gọi phải vào nhật ký: %d", len(db.calls))
	}
}

func TestMonitorRecordFailureDoesNotPanic(t *testing.T) {
	db := &fakeDB{failRec: true}
	m := New("ilis", db, db, time.Second, "healthy", ilis.CircuitClosed, slog.New(slog.NewTextHandler(io.Discard, nil)), nil)
	m.ObserveCall(context.Background(), ilis.CallRecord{OccurredAt: time.Now(), ResultCode: "ok"})
}
