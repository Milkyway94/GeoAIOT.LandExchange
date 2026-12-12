package syncer

import (
	"context"
	"fmt"
	"log/slog"
	"time"
	_ "time/tzdata" // ảnh distroless vẫn có múi giờ Asia/Ho_Chi_Minh

	"github.com/robfig/cron/v3"
)

// TimeZone là giờ của lịch đồng bộ (CLAUDE.md: giờ hiển thị Asia/Ho_Chi_Minh).
const TimeZone = "Asia/Ho_Chi_Minh"

// Schedule dựng lịch: ilis_full theo fullSpec, ilis_delta theo deltaSpec (docs/05 mục 5.2:
// 02:00 hằng ngày và mỗi 2 giờ). Mỗi mốc lịch chỉ xếp phiên vào hàng; worker chạy.
func Schedule(ctx context.Context, s *Syncer, fullSpec, deltaSpec string) (*cron.Cron, error) {
	loc, err := time.LoadLocation(TimeZone)
	if err != nil {
		return nil, fmt.Errorf("nạp múi giờ: %w", err)
	}
	c := cron.New(cron.WithLocation(loc))
	for _, item := range []struct{ spec, jobType string }{{fullSpec, JobFull}, {deltaSpec, JobDelta}} {
		jobType := item.jobType
		if _, err := c.AddFunc(item.spec, func() {
			if _, err := s.Enqueue(ctx, jobType, TriggerSched); err != nil {
				s.Logger.ErrorContext(ctx, "không xếp được phiên theo lịch", slog.String("job_type", jobType), slog.Any("err", err))
			}
		}); err != nil {
			return nil, fmt.Errorf("lịch %s %q không hợp lệ: %w", jobType, item.spec, err)
		}
	}
	return c, nil
}
