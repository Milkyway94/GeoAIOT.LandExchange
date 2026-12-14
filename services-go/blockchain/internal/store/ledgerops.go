package store

import (
	"context"
	"errors"
	"fmt"
	"strconv"
	"sync"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// Khoá khuyến nghị mức phiên (đề xuất của task T5.5, cùng dải với chainLockKey, batchLockKey): một bản
// sao giữ khoá thì chạy việc tương ứng, bản sao khác bỏ qua. Không đụng lớp 1: vòng gửi local_hash_chain
// không lấy khoá nào ở đây.
const (
	// SendLockBesu: vòng gửi lô lên Besu (một khoá ký, một tiến trình gửi; docs/runbooks/khoa-ghi-moc.md mục 1).
	SendLockBesu int64 = 761003
	// SendLockNDAChain: vòng gửi lô lên NDAChain (cùng lý do khi lớp này có đầu nối).
	SendLockNDAChain int64 = 761004
	// MonitorLockBesu: theo dõi sự kiện quản trị và đối chiếu ngược hợp đồng Besu.
	MonitorLockBesu int64 = 761005
)

// SendLockKey trả khoá vòng gửi của một lớp chuỗi khối; false với lớp 1.
func SendLockKey(n ledger.Network) (int64, bool) {
	switch n {
	case ledger.NetworkBesu:
		return SendLockBesu, true
	case ledger.NetworkNDAChain:
		return SendLockNDAChain, true
	}
	return 0, false
}

// SessionLock là khoá khuyến nghị mức phiên PostgreSQL (pg_try_advisory_lock) giữ trên một kết nối riêng
// lấy từ pool. Kết nối mất thì máy chủ tự nhả khoá; Hold phát hiện và thử lấy lại. Không dùng được sau
// PgBouncer chế độ transaction (khoá phiên cần kết nối cố định).
type SessionLock struct {
	pool *pgxpool.Pool
	key  int64
	mu   sync.Mutex
	conn *pgxpool.Conn
}

// SessionLock dựng khoá phiên với key.
func (s *Store) SessionLock(key int64) *SessionLock { return &SessionLock{pool: s.pool, key: key} }

// Hold trả true khi tiến trình này đang giữ khoá (đã giữ và kết nối còn sống, hoặc vừa lấy được).
func (l *SessionLock) Hold(ctx context.Context) (bool, error) {
	l.mu.Lock()
	defer l.mu.Unlock()
	if l.conn != nil {
		_, err := l.conn.Exec(ctx, `SELECT 1`)
		if err == nil {
			return true, nil
		}
		if ctx.Err() != nil {
			return false, ctx.Err()
		}
		// Kết nối hỏng: máy chủ đã nhả khoá. Đóng hẳn kết nối, không trả về pool.
		_ = l.conn.Conn().Close(context.WithoutCancel(ctx))
		l.conn.Release()
		l.conn = nil
	}
	c, err := l.pool.Acquire(ctx)
	if err != nil {
		return false, fmt.Errorf("lấy kết nối cho khoá %d: %w", l.key, err)
	}
	var got bool
	if err := c.QueryRow(ctx, `SELECT pg_try_advisory_lock($1)`, l.key).Scan(&got); err != nil {
		c.Release()
		return false, fmt.Errorf("pg_try_advisory_lock(%d): %w", l.key, err)
	}
	if !got {
		c.Release()
		return false, nil
	}
	l.conn = c
	return true, nil
}

// Release nhả khoá (nếu đang giữ) và trả kết nối.
func (l *SessionLock) Release(ctx context.Context) {
	l.mu.Lock()
	defer l.mu.Unlock()
	if l.conn == nil {
		return
	}
	if _, err := l.conn.Exec(ctx, `SELECT pg_advisory_unlock($1)`, l.key); err != nil {
		_ = l.conn.Conn().Close(context.WithoutCancel(ctx))
	}
	l.conn.Release()
	l.conn = nil
}

// RecentConfirmedGroups trả anchor_group_id của tối đa limit lô đã xác nhận gần nhất trên một lớp và
// một chain id (mẫu kiểm hợp đồng đang cấu hình lúc khởi động, task T5.5).
func (s *Store) RecentConfirmedGroups(ctx context.Context, network ledger.Network, chainID string, limit int) ([]string, error) {
	rows, err := s.pool.Query(ctx, `SELECT anchor_group_id::text FROM blockchain.blockchain_anchor
		WHERE network = $1::text::blockchain.anchor_network AND status = 'confirmed' AND chain_id = $2
		ORDER BY confirmed_at DESC NULLS LAST, created_at DESC LIMIT $3`, string(network), chainID, limit)
	if err != nil {
		return nil, fmt.Errorf("đọc lô đã xác nhận: %w", err)
	}
	return pgx.CollectRows(rows, pgx.RowTo[string])
}

// CountAnchorsOtherChain đếm lô của một lớp đã có chain id khác chain id cấu hình.
func (s *Store) CountAnchorsOtherChain(ctx context.Context, network ledger.Network, chainID string) (int64, error) {
	var n int64
	err := s.pool.QueryRow(ctx, `SELECT count(*) FROM blockchain.blockchain_anchor
		WHERE network = $1::text::blockchain.anchor_network AND chain_id IS NOT NULL AND chain_id <> $2`,
		string(network), chainID).Scan(&n)
	if err != nil {
		return 0, fmt.Errorf("đếm lô khác chain id: %w", err)
	}
	return n, nil
}

// ExistingGroups trả tập anchor_group_id trong ids có dòng blockchain_anchor trên lớp network.
func (s *Store) ExistingGroups(ctx context.Context, network ledger.Network, ids []string) (map[string]bool, error) {
	out := make(map[string]bool, len(ids))
	if len(ids) == 0 {
		return out, nil
	}
	rows, err := s.pool.Query(ctx, `SELECT DISTINCT anchor_group_id::text FROM blockchain.blockchain_anchor
		WHERE network = $1::text::blockchain.anchor_network AND anchor_group_id = ANY($2::uuid[])`, string(network), ids)
	if err != nil {
		return nil, fmt.Errorf("đối chiếu lô với blockchain_anchor: %w", err)
	}
	got, err := pgx.CollectRows(rows, pgx.RowTo[string])
	if err != nil {
		return nil, err
	}
	for _, g := range got {
		out[g] = true
	}
	return out, nil
}

// ContractActionPrefix là tiền tố mã thao tác quản trị hợp đồng ghi mốc (docs/09 mục 9.5, đề xuất T5.4).
const ContractActionPrefix = "ledger.contract."

// LastContractEventBlock trả số khối lớn nhất của các dòng ledger.contract.* đã ghi cho một hợp đồng
// trên một chain id; false khi chưa có dòng nào.
func (s *Store) LastContractEventBlock(ctx context.Context, chainID, contract string) (uint64, bool, error) {
	var raw *string
	err := s.pool.QueryRow(ctx, `SELECT max((details->>'block_number')::numeric)::text FROM blockchain.audit_log
		WHERE action_code LIKE 'ledger.contract.%' AND details->>'chain_id' = $1 AND details->>'contract_address' = $2`,
		chainID, contract).Scan(&raw)
	if err != nil && !errors.Is(err, pgx.ErrNoRows) {
		return 0, false, fmt.Errorf("đọc khối của sự kiện quản trị hợp đồng: %w", err)
	}
	if raw == nil {
		return 0, false, nil
	}
	n, err := strconv.ParseUint(*raw, 10, 64)
	if err != nil {
		return 0, false, fmt.Errorf("block_number trong nhật ký không hợp lệ: %q", *raw)
	}
	return n, true, nil
}
