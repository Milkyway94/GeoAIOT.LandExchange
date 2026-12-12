// Package partition tạo trước phân vùng tháng của land_parcel.integration_call_log khi khởi động
// và mỗi ngày một lần (docs/10 mục 10.6 "Phân vùng theo tháng", đề xuất của tài liệu, task T2.C2).
// Tác vụ không chạy thì dòng rơi vào phân vùng DEFAULT, không mất nhật ký gọi kết nối.
package partition

import (
	"context"
	"log/slog"
	"time"
)

// Mặc định theo docs/10 mục 10.6: tạo trước ba tháng, chạy mỗi ngày một lần.
const (
	DefaultMonthsAhead = 3
	DefaultInterval    = 24 * time.Hour
)

// Ensurer là phần store tạo phân vùng.
type Ensurer interface {
	EnsureCallLogPartitions(ctx context.Context, monthsAhead int) (int, error)
}

// Maintainer chạy hàm tạo phân vùng theo chu kỳ.
type Maintainer struct {
	Store       Ensurer
	MonthsAhead int
	Interval    time.Duration
	Logger      *slog.Logger
}

// RunOnce gọi hàm tạo phân vùng một lần và ghi nhật ký kết quả.
func (m *Maintainer) RunOnce(ctx context.Context) (int, error) {
	months := m.MonthsAhead
	if months <= 0 {
		months = DefaultMonthsAhead
	}
	n, err := m.Store.EnsureCallLogPartitions(ctx, months)
	if err != nil {
		return 0, err
	}
	m.Logger.InfoContext(ctx, "đã kiểm phân vùng tháng integration_call_log",
		slog.Int("created", n), slog.Int("months_ahead", months))
	return n, nil
}

// Run gọi RunOnce ngay rồi theo chu kỳ đến khi ctx huỷ. Lỗi chỉ ghi nhật ký (cảnh báo vận hành),
// không dừng service: phân vùng DEFAULT vẫn nhận dòng.
func (m *Maintainer) Run(ctx context.Context) error {
	interval := m.Interval
	if interval <= 0 {
		interval = DefaultInterval
	}
	t := time.NewTicker(interval)
	defer t.Stop()
	for {
		if _, err := m.RunOnce(ctx); err != nil && ctx.Err() == nil {
			m.Logger.ErrorContext(ctx, "tạo phân vùng tháng integration_call_log lỗi", slog.Any("err", err))
		}
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}
