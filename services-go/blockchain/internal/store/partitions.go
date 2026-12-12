package store

import (
	"context"
	"fmt"
	"regexp"
	"slices"
	"strconv"
	"strings"
	"time"
)

// EnsureAuditLogPartitions gọi blockchain.ensure_audit_log_partitions (db/blockchain V003): tạo phân vùng
// tháng hiện tại và monthsAhead tháng kế (ranh giới giờ Asia/Ho_Chi_Minh). Trả số phân vùng vừa tạo.
func (s *Store) EnsureAuditLogPartitions(ctx context.Context, monthsAhead int) (int, error) {
	var n int
	if err := s.pool.QueryRow(ctx, `SELECT blockchain.ensure_audit_log_partitions($1)`, monthsAhead).Scan(&n); err != nil {
		return 0, fmt.Errorf("tạo phân vùng tháng audit_log: %w", err)
	}
	return n, nil
}

// partitionNameRe là tên phân vùng tháng <bảng>_<yyyy>m<mm> (common.create_monthly_partition).
var partitionNameRe = regexp.MustCompile(`^audit_log_(\d{4})m(\d{2})$`)

// AuditLogPartitionMonths trả các tháng đã có phân vùng (ngày 1, UTC làm nhãn tháng), tăng dần. Đọc
// danh mục hệ thống (pg_inherits), không chạm dữ liệu.
func (s *Store) AuditLogPartitionMonths(ctx context.Context) ([]time.Time, error) {
	rows, err := s.pool.Query(ctx, `SELECT c.relname FROM pg_catalog.pg_inherits i
		JOIN pg_catalog.pg_class c ON c.oid = i.inhrelid
		WHERE i.inhparent = 'blockchain.audit_log'::regclass`)
	if err != nil {
		return nil, fmt.Errorf("đọc phân vùng audit_log: %w", err)
	}
	defer rows.Close()
	var out []time.Time
	for rows.Next() {
		var name string
		if err := rows.Scan(&name); err != nil {
			return nil, err
		}
		m := partitionNameRe.FindStringSubmatch(name)
		if m == nil {
			continue // audit_log_default
		}
		y, _ := strconv.Atoi(m[1])
		mo, _ := strconv.Atoi(m[2])
		out = append(out, time.Date(y, time.Month(mo), 1, 0, 0, 0, 0, time.UTC))
	}
	if err := rows.Err(); err != nil {
		return nil, err
	}
	slices.SortFunc(out, func(a, b time.Time) int { return a.Compare(b) })
	return out, nil
}

// hcmZone là múi giờ ranh giới tháng.
var hcmZone = func() *time.Location {
	if loc, err := time.LoadLocation("Asia/Ho_Chi_Minh"); err == nil {
		return loc
	}
	return time.FixedZone("ICT", 7*60*60)
}()

func monthStart(label time.Time) time.Time {
	return time.Date(label.Year(), label.Month(), 1, 0, 0, 0, 0, hcmZone)
}

// AuditLogDefaultRows đếm dòng nằm trong phân vùng DEFAULT. svc_blockchain không có quyền đọc thẳng
// bảng phân vùng, nên đếm qua bảng cha các dòng có occurred_at ngoài mọi phân vùng tháng: đúng tập
// dòng mà PostgreSQL định tuyến vào DEFAULT. Điều kiện là các khoảng hằng, để PostgreSQL loại các
// phân vùng tháng khỏi kế hoạch quét.
func (s *Store) AuditLogDefaultRows(ctx context.Context) (int64, error) {
	months, err := s.AuditLogPartitionMonths(ctx)
	if err != nil {
		return 0, err
	}
	var conds []string
	var args []any
	arg := func(t time.Time) string {
		args = append(args, t)
		return "$" + strconv.Itoa(len(args))
	}
	if len(months) == 0 {
		conds = append(conds, "true")
	} else {
		conds = append(conds, "occurred_at < "+arg(monthStart(months[0])))
		for i := 1; i < len(months); i++ {
			prevEnd := monthStart(months[i-1]).AddDate(0, 1, 0)
			if start := monthStart(months[i]); start.After(prevEnd) {
				conds = append(conds, "(occurred_at >= "+arg(prevEnd)+" AND occurred_at < "+arg(start)+")")
			}
		}
		conds = append(conds, "occurred_at >= "+arg(monthStart(months[len(months)-1]).AddDate(0, 1, 0)))
	}
	var n int64
	q := `SELECT count(*) FROM blockchain.audit_log WHERE ` + strings.Join(conds, " OR ")
	if err := s.pool.QueryRow(ctx, q, args...).Scan(&n); err != nil {
		return 0, fmt.Errorf("đếm dòng phân vùng DEFAULT của audit_log: %w", err)
	}
	return n, nil
}
