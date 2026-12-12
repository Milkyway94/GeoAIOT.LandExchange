package store

import (
	"context"
	"errors"
	"fmt"

	"github.com/jackc/pgx/v5"
)

// ErrSyncErrorNotFound báo không có bản ghi sync_error_queue khớp sự kiện parcel.locked.
var ErrSyncErrorNotFound = errors.New("không có bản ghi lỗi đồng bộ khớp sync_error_id và parcel_id")

// MarkParcelLocked đặt sync_error_queue.locked_parcel = true cho bản ghi lỗi đã gây khoá thửa
// (sự kiện parcel.locked của land-parcel-service; docs/05 mục 5.11 nguyên tắc 2). Khớp cả
// parcel_id để sự kiện của thửa khác không đánh dấu nhầm. Đã đánh dấu thì không đổi gì
// (changed = false). Không có bản ghi khớp thì trả ErrSyncErrorNotFound.
func (s *Store) MarkParcelLocked(ctx context.Context, syncErrorID, parcelID string) (changed bool, err error) {
	err = s.tx(ctx, func(t pgx.Tx) error {
		var already bool
		qerr := t.QueryRow(ctx, `SELECT locked_parcel FROM land_parcel.sync_error_queue
			WHERE id = $1 AND parcel_id = $2 FOR UPDATE`, syncErrorID, parcelID).Scan(&already)
		if errors.Is(qerr, pgx.ErrNoRows) {
			return ErrSyncErrorNotFound
		}
		if qerr != nil {
			return fmt.Errorf("đọc bản ghi lỗi đồng bộ: %w", qerr)
		}
		if already {
			return nil
		}
		if _, err := t.Exec(ctx, `UPDATE land_parcel.sync_error_queue SET locked_parcel = true,
			version = version + 1 WHERE id = $1`, syncErrorID); err != nil {
			return fmt.Errorf("đánh dấu locked_parcel: %w", err)
		}
		changed = true
		return nil
	})
	return changed, err
}
