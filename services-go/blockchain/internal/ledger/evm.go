package ledger

import (
	"context"
	"fmt"
)

// BesuAdapter là lớp 2: mạng Hyperledger Besu riêng cấp thành phố, IBFT 2.0 (docs/05 mục 5.19).
//
// Chưa hiện thực trong task T2.3 (docs/13 mục 13.8: "lớp Besu và NDAChain để trống"); việc dựng
// thuộc nhánh sổ cái Besu (docs/13 mục 13.11, T5.3). Thư viện dự kiến là go-ethereum
// (CẦN CHỐT: D-04, đề xuất chờ xác nhận). Mọi phương thức trả ErrNotImplemented: lô trên lớp này
// nằm chờ, không bao giờ được đánh dấu đã ghi và không có tx_hash giả.
type BesuAdapter struct{}

// Network trả besu.
func (BesuAdapter) Network() Network { return NetworkBesu }

// Submit chưa hiện thực.
func (BesuAdapter) Submit(context.Context, Batch) (Receipt, error) {
	return Receipt{}, fmt.Errorf("%w: %s", ErrNotImplemented, NetworkBesu)
}

// Verify chưa hiện thực.
func (BesuAdapter) Verify(context.Context, Batch) error {
	return fmt.Errorf("%w: %s", ErrNotImplemented, NetworkBesu)
}

// Health: chưa có đầu nối nên chưa kết nối.
func (BesuAdapter) Health(context.Context) Health { return HealthNotConnected }

// NDAChainAdapter là lớp 3: NDAChain, sổ cái quốc gia, đích đến từ Phase 3+ (docs/05 mục 5.19).
//
// Chưa kết nối, chưa có tài liệu kỹ thuật (CẦN CHỐT: CC-10). Mọi phương thức trả
// ErrNotImplemented.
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
