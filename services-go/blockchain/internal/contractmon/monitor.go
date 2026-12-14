package contractmon

import (
	"context"
	"log/slog"
	"time"
)

// Locker là khoá chọn một bản sao (store.SessionLock).
type Locker interface {
	Hold(ctx context.Context) (bool, error)
}

// Monitor chạy AdminWatcher và Reconciler theo chu kỳ, chỉ ở bản sao giữ Lock (bản sao khác bỏ qua lượt).
type Monitor struct {
	Watcher           *AdminWatcher
	Reconciler        *Reconciler
	Lock              Locker
	WatchInterval     time.Duration
	ReconcileInterval time.Duration
	Logger            *slog.Logger

	leader bool
}

func (m *Monitor) hold(ctx context.Context) bool {
	if m.Lock == nil {
		return true
	}
	ok, err := m.Lock.Hold(ctx)
	if err != nil {
		if ctx.Err() == nil {
			m.Logger.WarnContext(ctx, "không kiểm được khoá giám sát hợp đồng ghi mốc", slog.String("error", err.Error()))
		}
		ok = false
	}
	if ok != m.leader {
		m.leader = ok
		m.Logger.InfoContext(ctx, "giám sát hợp đồng ghi mốc Besu", slog.Bool("ban_sao_nay_chay", ok))
	}
	return ok
}

// Run chạy tới khi ctx huỷ. Lượt đầu chạy ngay.
func (m *Monitor) Run(ctx context.Context) error {
	watch := time.NewTicker(m.WatchInterval)
	defer watch.Stop()
	recon := time.NewTicker(m.ReconcileInterval)
	defer recon.Stop()
	m.watch(ctx)
	m.reconcile(ctx)
	for {
		select {
		case <-ctx.Done():
			return nil
		case <-watch.C:
			m.watch(ctx)
		case <-recon.C:
			m.reconcile(ctx)
		}
	}
}

func (m *Monitor) watch(ctx context.Context) {
	if m.Watcher == nil || !m.hold(ctx) {
		return
	}
	if _, err := m.Watcher.RunOnce(ctx); err != nil && ctx.Err() == nil {
		m.Logger.WarnContext(ctx, "đọc sự kiện quản trị hợp đồng ghi mốc chưa được, thử lại lượt sau", slog.String("error", err.Error()))
	}
}

func (m *Monitor) reconcile(ctx context.Context) {
	if m.Reconciler == nil || !m.hold(ctx) {
		return
	}
	if _, err := m.Reconciler.RunOnce(ctx); err != nil && ctx.Err() == nil {
		m.Logger.WarnContext(ctx, "đối chiếu ngược hợp đồng ghi mốc chưa được, thử lại lượt sau", slog.String("error", err.Error()))
	}
}
