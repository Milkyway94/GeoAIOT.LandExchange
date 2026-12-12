// Package partition giữ phân vùng tháng của blockchain.audit_log (docs/10 mục 10.6 "Phân vùng theo
// tháng", db/blockchain V003): gọi blockchain.ensure_audit_log_partitions khi khởi động và mỗi ngày
// một lần, tạo trước ba tháng; cảnh báo mức cao khi phân vùng DEFAULT có dòng hoặc số tháng đã có
// phân vùng phía trước dưới hai. Service không tự chuyển dòng ra khỏi DEFAULT (việc của người quản
// trị cụm, có biên bản).
package partition

import (
	"context"
	"log/slog"
	"time"
)

// MonthsAhead là số tháng tạo trước (docs/10 mục 10.6: "tạo trước ba tháng").
const MonthsAhead = 3

// MinMonthsAhead là ngưỡng cảnh báo số tháng đã có phân vùng phía trước (docs/10 mục 10.6).
const MinMonthsAhead = 2

// Interval là chu kỳ chạy (docs/10 mục 10.6: "mỗi ngày một lần và khi khởi động").
const Interval = 24 * time.Hour

// Store là phần store mà tác vụ dùng.
type Store interface {
	EnsureAuditLogPartitions(ctx context.Context, monthsAhead int) (int, error)
	AuditLogPartitionMonths(ctx context.Context) ([]time.Time, error)
	AuditLogDefaultRows(ctx context.Context) (int64, error)
}

// Report là kết quả một lượt.
type Report struct {
	Created int
	// Ahead là số tháng liên tiếp sau tháng hiện tại (giờ Asia/Ho_Chi_Minh) đã có phân vùng.
	Ahead int
	// CurrentMonth: tháng hiện tại đã có phân vùng.
	CurrentMonth bool
	// DefaultRows là số dòng ước tính trong audit_log_default (thống kê của PostgreSQL).
	DefaultRows int64
}

// Healthy cho biết không có điều kiện cảnh báo.
func (r Report) Healthy() bool {
	return r.CurrentMonth && r.Ahead >= MinMonthsAhead && r.DefaultRows == 0
}

// Maintainer chạy tác vụ.
type Maintainer struct {
	Store  Store
	Logger *slog.Logger
	Now    func() time.Time
}

func (m *Maintainer) now() time.Time {
	if m.Now != nil {
		return m.Now()
	}
	return time.Now()
}

// zone là múi giờ ranh giới tháng của common.create_monthly_partition.
var zone = func() *time.Location {
	if loc, err := time.LoadLocation("Asia/Ho_Chi_Minh"); err == nil {
		return loc
	}
	return time.FixedZone("ICT", 7*60*60)
}()

func monthOf(t time.Time) time.Time {
	l := t.In(zone)
	return time.Date(l.Year(), l.Month(), 1, 0, 0, 0, 0, time.UTC)
}

// CountAhead trả (tháng hiện tại có phân vùng, số tháng liên tiếp phía sau đã có phân vùng).
func CountAhead(now time.Time, months []time.Time) (bool, int) {
	have := map[time.Time]bool{}
	for _, m := range months {
		have[monthOf(m)] = true
	}
	cur := monthOf(now)
	n := 0
	for have[cur.AddDate(0, n+1, 0)] {
		n++
	}
	return have[cur], n
}

// RunOnce tạo phân vùng còn thiếu rồi kiểm tình trạng.
func (m *Maintainer) RunOnce(ctx context.Context) (Report, error) {
	var rep Report
	created, err := m.Store.EnsureAuditLogPartitions(ctx, MonthsAhead)
	if err != nil {
		return rep, err
	}
	rep.Created = created
	months, err := m.Store.AuditLogPartitionMonths(ctx)
	if err != nil {
		return rep, err
	}
	rep.CurrentMonth, rep.Ahead = CountAhead(m.now(), months)
	if rep.DefaultRows, err = m.Store.AuditLogDefaultRows(ctx); err != nil {
		return rep, err
	}
	return rep, nil
}

func (m *Maintainer) report(ctx context.Context) {
	rep, err := m.RunOnce(ctx)
	switch {
	case err != nil && ctx.Err() == nil:
		// Không tạo được phân vùng: dòng mới rơi vào DEFAULT, không mất nhật ký; vẫn là sự cố vận hành.
		m.Logger.ErrorContext(ctx, "không bảo đảm được phân vùng tháng của audit_log", slog.String("error", err.Error()),
			slog.String("alert", "audit_log_partition_ensure_failed"))
	case err != nil:
	case !rep.Healthy():
		m.Logger.ErrorContext(ctx, "phân vùng audit_log cần xử lý (docs/10 mục 10.6)",
			slog.String("alert", "audit_log_partition_unhealthy"), slog.Int64("default_rows", rep.DefaultRows),
			slog.Bool("current_month", rep.CurrentMonth), slog.Int("months_ahead", rep.Ahead), slog.Int("created", rep.Created))
	default:
		m.Logger.InfoContext(ctx, "phân vùng audit_log đủ", slog.Int("created", rep.Created), slog.Int("months_ahead", rep.Ahead))
	}
}

// Run chạy khi khởi động rồi mỗi Interval, đến khi ctx huỷ.
func (m *Maintainer) Run(ctx context.Context) error {
	t := time.NewTicker(Interval)
	defer t.Stop()
	for {
		m.report(ctx)
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}
