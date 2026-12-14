package ledger

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/common/hexutil"
)

// OperatorRPC là JSON-RPC vận hành của boot node (namespace IBFT, ETH), chỉ mở trong mạng riêng
// (infra/besu/README.md). rpc.Client của go-ethereum thoả interface này.
type OperatorRPC interface {
	CallContext(ctx context.Context, result any, method string, args ...any) error
}

// ErrNoOperatorRPC báo chưa cấu hình RPC vận hành: validators_online là null (không suy từ validator_count).
var ErrNoOperatorRPC = errors.New("chưa cấu hình RPC vận hành của boot node")

// ErrStalled báo mạng đứng: khối mới nhất cũ hơn stallBlocks chu kỳ khối. Không suy được số validator
// trực tuyến từ chữ ký khối (quy tắc besu_validators_online, docs/05 mục 5.19).
var ErrStalled = errors.New("mạng Besu đứng: khối mới nhất quá cũ")

// stallBlocks: khối mới nhất cũ hơn stallBlocks × chu kỳ khối là mạng đứng (docs/05 mục 5.19,
// besu_validators_online, đề xuất T5.4). CẦN CHỐT: CC-216.
const stallBlocks = 3

// signerWindowFactor: validator trực tuyến khi đã đề xuất ít nhất một khối trong cửa sổ
// signerWindowFactor × số validator khối gần nhất (docs/05 mục 5.19, đề xuất T5.4). CẦN CHỐT: CC-216.
const signerWindowFactor = 2

// WithOperatorRPC gắn RPC vận hành của boot node (tuỳ chọn) để đọc số validator trực tuyến. Gọi khi
// nối service, trước khi dùng đầu nối.
func (a *BesuAdapter) WithOperatorRPC(ops OperatorRPC) *BesuAdapter {
	a.ops = ops
	return a
}

func (a *BesuAdapter) clock() time.Time {
	if a.now != nil {
		return a.now()
	}
	return time.Now()
}

// stale cho biết khối có thời điểm ts (giây Unix) cũ hơn ngưỡng mạng đứng. BlockPeriod = 0 thì không kiểm.
func (a *BesuAdapter) stale(ts uint64) bool {
	if a.cfg.BlockPeriod <= 0 || ts > uint64(1<<62) {
		return false
	}
	return a.clock().Sub(time.Unix(int64(ts), 0)) > stallBlocks*a.cfg.BlockPeriod
}

type rpcBlock struct {
	Number    hexutil.Uint64 `json:"number"`
	Timestamp hexutil.Uint64 `json:"timestamp"`
}

type signerMetric struct {
	Address            common.Address `json:"address"`
	ProposedBlockCount hexutil.Uint64 `json:"proposedBlockCount"`
}

// ValidatorsOnline đếm validator đang ký khối theo quy tắc besu_validators_online (docs/05 mục 5.19,
// QT-AL7, đề xuất T5.4, CẦN CHỐT: CC-216): đọc ibft_getValidatorsByBlockNumber("latest") và
// ibft_getSignerMetrics trên RPC vận hành của boot node; một validator trực tuyến khi đã đề xuất ít
// nhất một khối trong 2 × số validator khối gần nhất. Mạng đứng thì ErrStalled (validators_online null,
// Health down). Không cấu hình RPC vận hành thì ErrNoOperatorRPC.
func (a *BesuAdapter) ValidatorsOnline(ctx context.Context) (int, error) {
	if !a.configured() {
		return 0, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	if a.ops == nil {
		return 0, ErrNoOperatorRPC
	}
	cctx, cancel := context.WithTimeout(ctx, a.cfg.CallTimeout)
	defer cancel()
	var head rpcBlock
	if err := a.ops.CallContext(cctx, &head, "eth_getBlockByNumber", "latest", false); err != nil {
		return 0, fmt.Errorf("eth_getBlockByNumber trên RPC vận hành: %w", err)
	}
	if a.stale(uint64(head.Timestamp)) {
		return 0, ErrStalled
	}
	var validators []common.Address
	if err := a.ops.CallContext(cctx, &validators, "ibft_getValidatorsByBlockNumber", "latest"); err != nil {
		return 0, fmt.Errorf("ibft_getValidatorsByBlockNumber: %w", err)
	}
	if len(validators) == 0 {
		return 0, errors.New("ibft_getValidatorsByBlockNumber trả danh sách rỗng")
	}
	window := uint64(signerWindowFactor * len(validators))
	from := uint64(0)
	if uint64(head.Number)+1 > window {
		from = uint64(head.Number) + 1 - window
	}
	var metrics []signerMetric
	if err := a.ops.CallContext(cctx, &metrics, "ibft_getSignerMetrics",
		hexutil.EncodeUint64(from), hexutil.EncodeUint64(uint64(head.Number))); err != nil {
		return 0, fmt.Errorf("ibft_getSignerMetrics: %w", err)
	}
	proposed := map[common.Address]bool{}
	for _, m := range metrics {
		if m.ProposedBlockCount > 0 {
			proposed[m.Address] = true
		}
	}
	online := 0
	for _, v := range validators {
		if proposed[v] {
			online++
		}
	}
	return online, nil
}

// headStale đọc khối mới nhất trên RPC ghi mốc và cho biết mạng đứng.
func (a *BesuAdapter) headStale(ctx context.Context) (bool, error) {
	if a.cfg.BlockPeriod <= 0 {
		return false, nil
	}
	h, err := a.backend.HeaderByNumber(ctx, nil)
	if err != nil {
		return false, err
	}
	return a.stale(h.Time), nil
}
