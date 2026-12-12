package store

import (
	"context"
	"fmt"

	"github.com/jackc/pgx/v5"
)

// EnsureCallLogPartitions gọi land_parcel.ensure_integration_call_log_partitions (land_parcel V007,
// task T2.C2): tạo phân vùng tháng hiện tại và monthsAhead tháng kế của integration_call_log, trả
// số phân vùng đã tạo; gọi lại không tạo trùng (docs/10 mục 10.6 "Phân vùng theo tháng").
func (s *Store) EnsureCallLogPartitions(ctx context.Context, monthsAhead int) (int, error) {
	var n int
	err := s.tx(ctx, func(t pgx.Tx) error {
		if err := t.QueryRow(ctx, `SELECT land_parcel.ensure_integration_call_log_partitions($1)`,
			monthsAhead).Scan(&n); err != nil {
			return fmt.Errorf("tạo phân vùng integration_call_log: %w", err)
		}
		return nil
	})
	return n, err
}
