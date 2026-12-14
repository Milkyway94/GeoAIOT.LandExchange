// Package verbosesweep tự tắt cửa sổ ghi tạm nội dung thông điệp khi hết hạn (docs/04 QT-IL2) và qua đó phát bản ghi
// kiểm toán config_change cùng cảnh báo integration_verbose_logging_disabled (QT-IL3, QT-IL9; docs/09 mục 9.5: "tắt
// bằng tay hoặc hết hạn"). Trước task T3.8 cửa sổ hết hạn chỉ được đóng muộn khi có lần bật, tắt kế tiếp và không có
// cảnh báo.
package verbosesweep

import (
	"context"
	"log/slog"
	"time"
)

// DefaultInterval là chu kỳ quét. Cửa sổ dài tối đa 60 phút (QT-IL2); cảnh báo tắt trễ nhiều nhất một chu kỳ, còn
// disabled_at ghi đúng expires_at.
const DefaultInterval = time.Minute

// Expirer đóng mọi cửa sổ đã hết hạn (store.Store).
type Expirer interface {
	ExpireVerboseWindows(ctx context.Context, now time.Time) (int, error)
}

// Sweeper chạy Expirer định kỳ.
type Sweeper struct {
	Store    Expirer
	Interval time.Duration
	Logger   *slog.Logger
	Now      func() time.Time
}

// Once quét một lần; lỗi ghi nhật ký vận hành và trả về để bên gọi đếm.
func (s *Sweeper) Once(ctx context.Context) error {
	now := time.Now
	if s.Now != nil {
		now = s.Now
	}
	n, err := s.Store.ExpireVerboseWindows(ctx, now())
	if err != nil {
		s.Logger.ErrorContext(ctx, "không tự tắt được cửa sổ ghi tạm hết hạn", slog.Any("err", err))
		return err
	}
	if n > 0 {
		s.Logger.InfoContext(ctx, "đã tự tắt cửa sổ ghi tạm hết hạn", slog.Int("count", n))
	}
	return nil
}

// Run quét ngay khi khởi động rồi theo chu kỳ đến khi ctx huỷ. Lỗi một lần quét không dừng service.
func (s *Sweeper) Run(ctx context.Context) error {
	interval := s.Interval
	if interval <= 0 {
		interval = DefaultInterval
	}
	_ = s.Once(ctx)
	tk := time.NewTicker(interval)
	defer tk.Stop()
	for {
		select {
		case <-ctx.Done():
			return nil
		case <-tk.C:
			_ = s.Once(ctx)
		}
	}
}
