package store

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"
)

// PublicAnchor là bản ghi blockchain_anchor đã xác nhận trên Besu, chỉ gồm bảy trường công khai
// của API sổ cái minh bạch (contracts/openapi/blockchain-service.openapi.yaml, PublicLedgerAnchor;
// docs/04 mục 3.13b). Không có id, anchor_group_id, anchor_mode, anchor_role, record_hash, người
// thực hiện, target hay mã hồ sơ.
type PublicAnchor struct {
	Network     string
	BlockNumber int64
	TxHash      string
	MerkleRoot  []byte
	EventCount  int
	ChainID     *string
	ConfirmedAt time.Time
}

// PublicAnchorFilter là bộ lọc chính xác tuỳ chọn của danh sách sổ cái công khai.
type PublicAnchorFilter struct {
	BlockNumber *int64
	TxHash      string
}

// publicBesuAnchorCols: chỉ đọc các cột công khai từ blockchain.blockchain_anchor.
const publicBesuAnchorCols = `network::text, block_number, tx_hash, merkle_root, event_count, chain_id, confirmed_at`

// publicBesuAnchorWhere là điều kiện cố định của API công khai: chỉ lô Besu đã xác nhận, và chỉ
// dòng có đủ các trường công khai bắt buộc (lược đồ đóng không cho phép null). Không có nhánh hay
// cờ nào bỏ điều kiện này.
const publicBesuAnchorWhere = `network = 'besu' AND status = 'confirmed'
	AND block_number IS NOT NULL AND tx_hash IS NOT NULL AND chain_id IS NOT NULL AND confirmed_at IS NOT NULL`

func scanPublicAnchor(r pgx.Row) (PublicAnchor, error) {
	var a PublicAnchor
	err := r.Scan(&a.Network, &a.BlockNumber, &a.TxHash, &a.MerkleRoot, &a.EventCount, &a.ChainID, &a.ConfirmedAt)
	return a, err
}

// ListPublicBesuAnchors trả một trang lô Besu đã xác nhận (block_number giảm dần, rồi confirmed_at
// giảm dần), kèm tổng số dòng khớp. Bộ lọc block_number/tx_hash là khớp chính xác và tuỳ chọn.
func (s *Store) ListPublicBesuAnchors(ctx context.Context, f PublicAnchorFilter, page, size int) ([]PublicAnchor, int, error) {
	where := publicBesuAnchorWhere
	var args []any
	if f.BlockNumber != nil {
		args = append(args, *f.BlockNumber)
		where += fmt.Sprintf(" AND block_number = $%d", len(args))
	}
	if f.TxHash != "" {
		args = append(args, f.TxHash)
		where += fmt.Sprintf(" AND tx_hash = $%d", len(args))
	}
	var total int
	if err := s.read.QueryRow(ctx, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE `+where, args...).Scan(&total); err != nil {
		return nil, 0, fmt.Errorf("đếm lô Besu công khai: %w", err)
	}
	limit := len(args) + 1
	offset := len(args) + 2
	rows, err := s.read.Query(ctx, `SELECT `+publicBesuAnchorCols+` FROM blockchain.blockchain_anchor
		WHERE `+where+` ORDER BY block_number DESC, confirmed_at DESC, tx_hash DESC
		LIMIT $`+fmt.Sprint(limit)+` OFFSET $`+fmt.Sprint(offset),
		append(append([]any{}, args...), size, (page-1)*size)...)
	if err != nil {
		return nil, 0, fmt.Errorf("đọc lô Besu công khai: %w", err)
	}
	defer rows.Close()
	var out []PublicAnchor
	for rows.Next() {
		a, err := scanPublicAnchor(rows)
		if err != nil {
			return nil, 0, fmt.Errorf("đọc lô Besu công khai: %w", err)
		}
		out = append(out, a)
	}
	if err := rows.Err(); err != nil {
		return nil, 0, fmt.Errorf("đọc lô Besu công khai: %w", err)
	}
	return out, total, nil
}

// GetPublicBesuAnchor trả một lô Besu đã xác nhận theo tx_hash; trả pgx.ErrNoRows khi không có
// (bao gồm lô pending/submitted/failed hay lô của lớp khác).
func (s *Store) GetPublicBesuAnchor(ctx context.Context, txHash string) (PublicAnchor, error) {
	a, err := scanPublicAnchor(s.read.QueryRow(ctx, `SELECT `+publicBesuAnchorCols+`
		FROM blockchain.blockchain_anchor WHERE `+publicBesuAnchorWhere+` AND tx_hash = $1`, txHash))
	if errors.Is(err, pgx.ErrNoRows) {
		return PublicAnchor{}, err
	}
	if err != nil {
		return PublicAnchor{}, fmt.Errorf("đọc lô Besu công khai: %w", err)
	}
	return a, nil
}
