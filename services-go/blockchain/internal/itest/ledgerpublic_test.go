//go:build integration

package itest

import (
	"bytes"
	"context"
	"errors"
	"strings"
	"testing"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// TestPublicBesuAnchorQueryFiltersConfirmedBesu: API công khai chỉ trả lô besu đã confirmed; lô
// besu pending và lô local_hash_chain confirmed bị loại ở tầng truy vấn; lọc block_number/tx_hash
// khớp chính xác; Get trả pgx.ErrNoRows cho pending và local.
func TestPublicBesuAnchorQueryFiltersConfirmedBesu(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()

	txBesu := "0x" + strings.Repeat("a1", 32)
	txPending := "0x" + strings.Repeat("b2", 32)
	txLocal := "0x" + strings.Repeat("c3", 32)
	root := bytes.Repeat([]byte{0xab}, 32)
	confirmedAt := time.Date(2026, 12, 18, 10, 15, 30, 0, time.UTC)

	// Một lô besu confirmed với đủ bảy trường công khai.
	if _, err := adminPool.Exec(ctx, `INSERT INTO blockchain.blockchain_anchor
		(anchor_mode, network, anchor_role, merkle_root, event_count, chain_id, tx_hash, block_number, status, confirmed_at)
		VALUES ('batch', 'besu', 'primary', $1, 3, '92612', $2, 100, 'confirmed', $3)`,
		root, txBesu, confirmedAt); err != nil {
		t.Fatalf("chèn lô besu confirmed: %v", err)
	}
	// Một lô besu pending (chưa xác nhận) với cùng chain id và một số khối khác.
	if _, err := adminPool.Exec(ctx, `INSERT INTO blockchain.blockchain_anchor
		(anchor_mode, network, anchor_role, merkle_root, event_count, chain_id, tx_hash, block_number, status)
		VALUES ('batch', 'besu', 'primary', $1, 2, '92612', $2, 200, 'pending')`,
		root, txPending); err != nil {
		t.Fatalf("chèn lô besu pending: %v", err)
	}
	// Một lô local_hash_chain confirmed (không có block_number/chain_id).
	if _, err := adminPool.Exec(ctx, `INSERT INTO blockchain.blockchain_anchor
		(anchor_mode, network, anchor_role, merkle_root, event_count, tx_hash, status, confirmed_at)
		VALUES ('batch', 'local_hash_chain', 'primary', $1, 1, $2, 'confirmed', $3)`,
		root, txLocal, confirmedAt); err != nil {
		t.Fatalf("chèn lô local confirmed: %v", err)
	}

	list, total, err := e.st.ListPublicBesuAnchors(ctx, store.PublicAnchorFilter{}, 1, 20)
	if err != nil {
		t.Fatalf("đọc danh sách công khai: %v", err)
	}
	if total != 1 || len(list) != 1 {
		t.Fatalf("chỉ được trả đúng 1 lô besu confirmed, được total=%d len=%d: %+v", total, len(list), list)
	}
	a := list[0]
	if a.Network != "besu" || a.BlockNumber != 100 || a.TxHash != txBesu || a.EventCount != 3 ||
		!bytes.Equal(a.MerkleRoot, root) || a.ChainID == nil || *a.ChainID != "92612" || !a.ConfirmedAt.Equal(confirmedAt) {
		t.Fatalf("bảy trường công khai sai: %+v", a)
	}

	// Lọc block_number chính xác.
	n := int64(100)
	got, n1, err := e.st.ListPublicBesuAnchors(ctx, store.PublicAnchorFilter{BlockNumber: &n}, 1, 20)
	if err != nil || n1 != 1 || len(got) != 1 || got[0].TxHash != txBesu {
		t.Fatalf("lọc block_number=100 phải trả lô besu confirmed: %+v %d %v", got, n1, err)
	}
	n = 101
	got, n1, err = e.st.ListPublicBesuAnchors(ctx, store.PublicAnchorFilter{BlockNumber: &n}, 1, 20)
	if err != nil || n1 != 0 || len(got) != 0 {
		t.Fatalf("lọc block_number=101 phải rỗng: %+v %d %v", got, n1, err)
	}
	// Lọc tx_hash chính xác: khớp lô confirmed; tx pending/local không được trả.
	got, n1, err = e.st.ListPublicBesuAnchors(ctx, store.PublicAnchorFilter{TxHash: txBesu}, 1, 20)
	if err != nil || n1 != 1 || len(got) != 1 || got[0].TxHash != txBesu {
		t.Fatalf("lọc tx_hash besu confirmed: %+v %d %v", got, n1, err)
	}
	for _, tx := range []string{txPending, txLocal, "0x" + strings.Repeat("ff", 32)} {
		got, n1, err = e.st.ListPublicBesuAnchors(ctx, store.PublicAnchorFilter{TxHash: tx}, 1, 20)
		if err != nil || n1 != 0 || len(got) != 0 {
			t.Fatalf("lọc tx_hash %s phải rỗng: %+v %d %v", tx, got, n1, err)
		}
	}

	// Get theo tx_hash: chỉ lô besu confirmed; pending và local trả pgx.ErrNoRows.
	a, err = e.st.GetPublicBesuAnchor(ctx, txBesu)
	if err != nil || a.TxHash != txBesu || a.BlockNumber != 100 {
		t.Fatalf("Get lô besu confirmed: %+v %v", a, err)
	}
	for _, tx := range []string{txPending, txLocal, "0x" + strings.Repeat("ff", 32)} {
		if _, err := e.st.GetPublicBesuAnchor(ctx, tx); !errors.Is(err, pgx.ErrNoRows) {
			t.Fatalf("Get %s phải trả pgx.ErrNoRows, được %v", tx, err)
		}
	}
}
