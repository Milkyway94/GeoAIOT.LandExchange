package ledger

import (
	"bytes"
	"context"
	"errors"
	"fmt"

	"gddd-cantho/services-go/blockchain/internal/chain"
	"gddd-cantho/services-go/blockchain/internal/merkle"
)

// ChainReader đọc mắt chuỗi trong transaction_hash_chain cùng chain_hash của mắt liền trước.
type ChainReader interface {
	// LinksWithPrev trả mắt chuỗi của các seq; prev là chain_hash của mắt liền trước mỗi mắt
	// (nil với mắt đầu chuỗi). Seq không tồn tại thì không có trong kết quả.
	LinksWithPrev(ctx context.Context, seqs []int64) (links map[int64]chain.Link, prev map[int64][]byte, err error)
	// Ping kiểm kết nối cơ sở dữ liệu.
	Ping(ctx context.Context) error
}

// LocalHashStore là lớp 1: chuỗi băm nội bộ trong PostgreSQL (transaction_hash_chain). Không
// phải mạng blockchain: không node, không đồng thuận, không tx_hash, không số khối (docs/05 mục
// 5.19). "Ghi mốc" một lô trên lớp này là xác nhận merkle_root của lô dựng đúng từ các mắt chuỗi
// đã nằm trong bảng bất biến, và từng mắt nối đúng vào mắt liền trước.
type LocalHashStore struct {
	Chain ChainReader
}

// Network trả local_hash_chain.
func (LocalHashStore) Network() Network { return NetworkLocalHashChain }

// Submit kiểm lô với chuỗi rồi xác nhận. Không có tx_hash, block_number, chain_id
// (chk_anchor_local_no_block).
func (s LocalHashStore) Submit(ctx context.Context, b Batch) (Receipt, error) {
	if err := s.Verify(ctx, b); err != nil {
		return Receipt{}, err
	}
	return Receipt{Status: StatusConfirmed}, nil
}

// Verify dựng lại merkle_root từ record_hash của lô, rồi đối chiếu từng lá với mắt chuỗi tại seq
// và kiểm mắt đó nối đúng (docs/04 mục 3.16: "tính lại mã băm và so với mắt chuỗi").
func (s LocalHashStore) Verify(ctx context.Context, b Batch) error {
	if len(b.Leaves) == 0 {
		return fmt.Errorf("%w: lô %s không có bản ghi", ErrIntegrity, b.AnchorID)
	}
	hashes := make([][]byte, len(b.Leaves))
	seqs := make([]int64, len(b.Leaves))
	for i, l := range b.Leaves {
		hashes[i] = l.RecordHash
		seqs[i] = l.Seq
	}
	root, err := merkle.Root(hashes)
	if err != nil {
		return fmt.Errorf("%w: %v", ErrIntegrity, err)
	}
	if !bytes.Equal(root, b.MerkleRoot) {
		return fmt.Errorf("%w: merkle_root của lô %s không khớp các mắt chuỗi", ErrIntegrity, b.AnchorID)
	}
	links, prev, err := s.Chain.LinksWithPrev(ctx, seqs)
	if err != nil {
		return fmt.Errorf("đọc chuỗi băm: %w", err)
	}
	for _, l := range b.Leaves {
		link, ok := links[l.Seq]
		if !ok {
			return fmt.Errorf("%w: không có mắt chuỗi seq %d", ErrIntegrity, l.Seq)
		}
		if !bytes.Equal(link.RecordHash, l.RecordHash) {
			return fmt.Errorf("%w: record_hash tại seq %d khác bản ghi trong lô", ErrIntegrity, l.Seq)
		}
		if err := chain.Check(link, prev[l.Seq]); err != nil {
			var br chain.Break
			if errors.As(err, &br) {
				return fmt.Errorf("%w: %v", ErrIntegrity, err)
			}
			return err
		}
	}
	return nil
}

// Health: lớp 1 nằm cùng cơ sở dữ liệu với service.
func (s LocalHashStore) Health(ctx context.Context) Health {
	if err := s.Chain.Ping(ctx); err != nil {
		return HealthDown
	}
	return HealthHealthy
}
