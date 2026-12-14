// Package monitor ghi nhật ký gọi kết nối và tính trạng thái đầu nối theo docs/05 mục 5.1:
// p95 độ trễ trong cửa sổ 15 phút so với latency_warning_ms, tỷ lệ lỗi từ 1% trở lên là
// degraded, mất kết nối (bộ ngắt mạch mở) quá 15 phút là down. Vượt ngưỡng chỉ cảnh báo
// (integration.degraded), không chặn nghiệp vụ.
package monitor

import (
	"context"
	"log/slog"
	"sort"
	"sync"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// Cửa sổ đo và mốc down theo docs/05 mục 5.1.
const (
	Window       = 15 * time.Minute
	DownAfter    = 15 * time.Minute
	errorRateBps = 100 // 1% tính theo phần vạn
)

// Giá trị enum integration_status (db/land_parcel V001).
const (
	StatusHealthy  = "healthy"
	StatusDegraded = "degraded"
	StatusDown     = "down"
)

// Recorder ghi integration_call_log.
type Recorder interface {
	RecordCall(ctx context.Context, endpoint string, r ilis.CallRecord) error
}

// HealthWriter ghi trạng thái đầu nối.
type HealthWriter interface {
	UpdateHealth(ctx context.Context, h store.HealthUpdate) error
}

type sample struct {
	at      time.Time
	latency time.Duration
	failed  bool
}

// Monitor là ilis.CallObserver của đầu nối.
type Monitor struct {
	endpoint string
	rec      Recorder
	hw       HealthWriter
	warning  time.Duration
	logger   *slog.Logger
	now      func() time.Time

	mu       sync.Mutex
	samples  []sample
	status   string
	circuit  ilis.CircuitState
	openedAt time.Time
	// writtenCircuit là trạng thái bộ ngắt mạch đã ghi xuống integration_endpoint.
	writtenCircuit ilis.CircuitState
}

// New dựng Monitor. status, circuit là giá trị hiện có trong integration_endpoint.
// CẦN CHỐT: CC-78 — ngưỡng độ trễ riêng từng đầu nối; đọc từ latency_warning_ms (mặc định
// 1.000 ms ở db/).
func New(endpoint string, rec Recorder, hw HealthWriter, latencyWarning time.Duration, status string, circuit ilis.CircuitState, logger *slog.Logger, now func() time.Time) *Monitor {
	if now == nil {
		now = time.Now
	}
	return &Monitor{endpoint: endpoint, rec: rec, hw: hw, warning: latencyWarning, logger: logger,
		now: now, status: status, circuit: circuit, writtenCircuit: circuit}
}

// ObserveCall ghi nhật ký gọi kết nối rồi đánh giá trạng thái đầu nối.
func (m *Monitor) ObserveCall(ctx context.Context, r ilis.CallRecord) {
	if err := m.rec.RecordCall(context.WithoutCancel(ctx), m.endpoint, r); err != nil {
		// Không bỏ qua im lặng: nhật ký gọi kết nối là bắt buộc, lỗi ghi phải lên cảnh báo vận hành.
		m.logger.ErrorContext(ctx, "không ghi được nhật ký gọi kết nối", slog.String("endpoint", m.endpoint),
			slog.String("operation", r.Operation), slog.Any("err", err))
	}
	m.mu.Lock()
	m.samples = append(m.samples, sample{at: r.OccurredAt, latency: r.Latency, failed: r.ErrorClass != ""})
	upd, ok := m.evaluateLocked(false)
	m.mu.Unlock()
	if ok {
		m.write(ctx, upd)
	}
}

// OnCircuitChange nhận đổi trạng thái bộ ngắt mạch.
func (m *Monitor) OnCircuitChange(st ilis.CircuitState) {
	m.mu.Lock()
	opened := st == ilis.CircuitOpen && m.circuit != ilis.CircuitOpen
	if opened {
		m.openedAt = m.now()
	}
	m.circuit = st
	upd, ok := m.evaluateLocked(opened)
	m.mu.Unlock()
	if ok {
		m.write(context.Background(), upd)
	}
}

func (m *Monitor) write(ctx context.Context, upd store.HealthUpdate) {
	if err := m.hw.UpdateHealth(context.WithoutCancel(ctx), upd); err != nil {
		m.logger.ErrorContext(ctx, "không cập nhật được trạng thái đầu nối", slog.String("endpoint", m.endpoint), slog.Any("err", err))
		return
	}
	if upd.EmitDegraded {
		m.logger.WarnContext(ctx, "đầu nối suy giảm", slog.String("endpoint", m.endpoint),
			slog.String("status", upd.Status), slog.String("circuit_state", upd.CircuitState))
	}
}

// Status trả trạng thái hiện tại (kiểm thử, readiness).
func (m *Monitor) Status() (string, ilis.CircuitState) {
	m.mu.Lock()
	defer m.mu.Unlock()
	return m.status, m.circuit
}

func (m *Monitor) evaluateLocked(circuitOpened bool) (store.HealthUpdate, bool) {
	now := m.now()
	cut := now.Add(-Window)
	kept := m.samples[:0]
	for _, s := range m.samples {
		if !s.at.Before(cut) {
			kept = append(kept, s)
		}
	}
	m.samples = kept
	p95, avg, failed := stats(m.samples)
	status := StatusHealthy
	n := int64(len(m.samples))
	if (n > 0 && p95 > m.warning) || (n > 0 && failed*10000 >= errorRateBps*n) || m.circuit != ilis.CircuitClosed {
		status = StatusDegraded
	}
	if m.circuit == ilis.CircuitOpen && !m.openedAt.IsZero() && now.Sub(m.openedAt) > DownAfter {
		status = StatusDown
	}
	statusChanged := status != m.status
	if !statusChanged && !circuitOpened && m.circuit == m.writtenCircuit {
		return store.HealthUpdate{}, false
	}
	emit := circuitOpened || (statusChanged && (status == StatusDegraded || status == StatusDown))
	m.status = status
	m.writtenCircuit = m.circuit
	var avgMs *int
	if n > 0 {
		v := int(avg.Milliseconds())
		avgMs = &v
	}
	return store.HealthUpdate{Code: m.endpoint, Status: status, AvgLatencyMs: avgMs,
		CircuitState: string(m.circuit), EmitDegraded: emit, At: now}, true
}

func stats(s []sample) (p95, avg time.Duration, failed int64) {
	if len(s) == 0 {
		return 0, 0, 0
	}
	lat := make([]time.Duration, 0, len(s))
	var sum time.Duration
	for _, x := range s {
		lat = append(lat, x.latency)
		sum += x.latency
		if x.failed {
			failed++
		}
	}
	sort.Slice(lat, func(i, j int) bool { return lat[i] < lat[j] })
	idx := (len(lat)*95+99)/100 - 1
	if idx < 0 {
		idx = 0
	}
	return lat[idx], sum / time.Duration(len(lat)), failed
}

// SetLatencyWarning đổi ngưỡng cảnh báo độ trễ khi cán bộ sửa integration_endpoint.latency_warning_ms
// (PATCH /api/v1/admin/integrations/{code}, task T3.1); áp từ lần đánh giá kế tiếp.
func (m *Monitor) SetLatencyWarning(d time.Duration) {
	m.mu.Lock()
	defer m.mu.Unlock()
	m.warning = d
}
