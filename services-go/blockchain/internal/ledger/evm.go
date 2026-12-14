package ledger

import (
	"context"
	"fmt"
)

// NDAChainAdapter là lớp 3: NDAChain, sổ cái quốc gia, đích đến từ Phase 3+ (docs/05 mục 5.19).
//
// Chưa kết nối, chưa có tài liệu kỹ thuật (CẦN CHỐT: CC-10). Mọi phương thức trả
// ErrNotImplemented. NDAChain tương thích EVM nên dự kiến dùng lại BesuAdapter với RPC, chain ID và
// địa chỉ hợp đồng khác (docs/05 mục 5.19 "Lớp ndachain"); chưa làm tới khi có tài liệu kỹ thuật.
type NDAChainAdapter struct{}

// Network trả ndachain.
func (NDAChainAdapter) Network() Network { return NetworkNDAChain }

// Submit chưa hiện thực.
func (NDAChainAdapter) Submit(context.Context, Batch) (Receipt, error) {
	return Receipt{}, fmt.Errorf("%w: %s", ErrNotImplemented, NetworkNDAChain)
}

// Verify chưa hiện thực.
func (NDAChainAdapter) Verify(context.Context, Batch) error {
	return fmt.Errorf("%w: %s", ErrNotImplemented, NetworkNDAChain)
}

// Health: chưa kết nối.
func (NDAChainAdapter) Health(context.Context) Health { return HealthNotConnected }
