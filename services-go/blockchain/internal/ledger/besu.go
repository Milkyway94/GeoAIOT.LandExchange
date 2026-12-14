package ledger

import (
	"bytes"
	"context"
	"crypto/ecdsa"
	"errors"
	"fmt"
	"log/slog"
	"math/big"
	"sync"
	"time"

	ethereum "github.com/ethereum/go-ethereum"
	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/core/types"
	"github.com/ethereum/go-ethereum/crypto"
	"github.com/google/uuid"

	"gddd-cantho/services-go/blockchain/internal/ledger/anchorregistry"
	"gddd-cantho/services-go/blockchain/internal/merkle"
)

// EVMBackend là phần JSON-RPC Ethereum mà BesuAdapter dùng (docs/05 mục 5.19: eth_sendRawTransaction,
// eth_getTransactionReceipt, eth_call, eth_blockNumber). ethclient.Client (mạng thật) và
// simulated.Client của go-ethereum (kiểm thử) cùng thoả interface này.
type EVMBackend interface {
	bind.ContractBackend
	ethereum.ChainIDReader
	ethereum.BlockNumberReader
	ethereum.TransactionReader
}

// BesuConfig là cấu hình đầu nối một mạng EVM chạy hợp đồng AnchorRegistry (task T5.1).
type BesuConfig struct {
	// ChainID của mạng. CẦN CHỐT: BESU-CHAIN-ID (mạng thử T5.2 dùng 92612).
	ChainID *big.Int
	// Contract là địa chỉ hợp đồng AnchorRegistry đã deploy.
	Contract common.Address
	// Confirmations là số khối tối thiểu (tính cả khối chứa giao dịch) để coi là đã hoàn tất.
	// CẦN CHỐT: besu_finality_depth (docs/05 mục 5.19); IBFT 2.0 hoàn tất ngay nên về lý thuyết là 1.
	Confirmations uint64
	// ReceiptTimeout là thời gian chờ biên nhận và độ sâu khối trong một lần Submit; hết hạn thì lô ở
	// submitted kèm tx_hash, lần sau hỏi lại.
	ReceiptTimeout time.Duration
	// CallTimeout là thời hạn một lời gọi JSON-RPC.
	CallTimeout time.Duration
	// RPCRetry là giãn cách giữa các lần thử lại khi lỗi mạng, lỗi node trong một lần Submit hoặc
	// Verify (docs/05 quy tắc besu_retry). Hết danh sách thì trả lỗi tạm thời: lô vào hàng đợi chờ của
	// worker, được thử lại không giới hạn (docs/09 mục 9.6). CẦN CHỐT: besu_retry — số lần tối đa.
	RPCRetry []time.Duration
	// PollInterval là chu kỳ hỏi biên nhận; 0 thì dùng defaultPollInterval.
	PollInterval time.Duration
	// GasLimit cố định cho giao dịch ghi mốc; 0 thì ước lượng bằng eth_estimateGas (cũng là bước phát
	// hiện revert trước khi gửi).
	GasLimit uint64
	// BlockPeriod là chu kỳ khối của genesis (blockperiodseconds). Khối mới nhất cũ hơn 3 × BlockPeriod
	// là mạng đứng: Health down, validators_online null (docs/05 mục 5.19 besu_validators_online, đề
	// xuất T5.4). 0 thì không kiểm. CẦN CHỐT: CC-216.
	BlockPeriod time.Duration
}

// defaultPollInterval là chu kỳ hỏi biên nhận khi cấu hình để 0.
const defaultPollInterval = 500 * time.Millisecond

// BesuAdapter là lớp 2: mạng Hyperledger Besu riêng cấp thành phố, IBFT 2.0 (docs/05 mục 5.19), qua
// hợp đồng AnchorRegistry (docs/09 mục 9.6 "Hợp đồng ghi mốc trên lớp chuỗi khối"). Thư viện
// go-ethereum theo đề xuất D-04 (docs/13 mục 13.2, chờ xác nhận).
//
// Chỉ gửi anchor_group_id, merkle_root, event_count: không có record_id, record_type hay nội dung
// hồ sơ (quy tắc besu_hash_only). Giá trị zero (&BesuAdapter{}) là lớp chưa cấu hình: mọi lần gửi trả
// ErrNotConfigured, lô nằm chờ.
type BesuAdapter struct {
	cfg      BesuConfig
	backend  EVMBackend
	key      *ecdsa.PrivateKey
	from     common.Address
	contract *anchorregistry.AnchorRegistry
	logger   *slog.Logger
	// ops là RPC vận hành của boot node (tuỳ chọn), chỉ để đọc số validator trực tuyến.
	ops OperatorRPC
	// now thay đồng hồ khi kiểm thử.
	now func() time.Time

	// mu tuần tự hoá bước đọc nonce, ký, gửi khi nhiều lần gửi chạy đồng thời trong một tiến trình.
	// Nonce luôn đọc từ node (eth_getTransactionCount "pending", tính cả giao dịch trong pool), không
	// giữ bộ đếm cục bộ: giao dịch rơi khỏi pool (node khởi động lại) không để lại khoảng trống nonce
	// làm kẹt mọi giao dịch sau.
	mu sync.Mutex
}

// NewBesuAdapter dựng đầu nối. Không gọi mạng: Besu không khả dụng lúc khởi động không được chặn
// service (lô nằm chờ). Khoá ký chỉ giữ trong bộ nhớ, không bao giờ ghi nhật ký.
func NewBesuAdapter(cfg BesuConfig, backend EVMBackend, key *ecdsa.PrivateKey, logger *slog.Logger) (*BesuAdapter, error) {
	if backend == nil || key == nil {
		return nil, errors.New("BesuAdapter cần backend và khoá ký")
	}
	if cfg.ChainID == nil || cfg.ChainID.Sign() <= 0 {
		return nil, errors.New("BesuAdapter: chain id phải dương")
	}
	if cfg.Contract == (common.Address{}) {
		return nil, errors.New("BesuAdapter: thiếu địa chỉ hợp đồng")
	}
	if cfg.Confirmations < 1 {
		return nil, errors.New("BesuAdapter: số xác nhận phải >= 1")
	}
	if cfg.ReceiptTimeout <= 0 || cfg.CallTimeout <= 0 {
		return nil, errors.New("BesuAdapter: thời gian chờ phải dương")
	}
	if cfg.PollInterval <= 0 {
		cfg.PollInterval = defaultPollInterval
	}
	c, err := anchorregistry.NewAnchorRegistry(cfg.Contract, backend)
	if err != nil {
		return nil, fmt.Errorf("binding AnchorRegistry: %w", err)
	}
	if logger == nil {
		logger = slog.New(slog.DiscardHandler)
	}
	return &BesuAdapter{cfg: cfg, backend: backend, key: key, from: crypto.PubkeyToAddress(key.PublicKey),
		contract: c, logger: logger}, nil
}

// Network trả besu.
func (*BesuAdapter) Network() Network { return NetworkBesu }

// Signer trả địa chỉ tài khoản ký (initialWriter của hợp đồng); không phải bí mật.
func (a *BesuAdapter) Signer() common.Address { return a.from }

func (a *BesuAdapter) configured() bool { return a != nil && a.backend != nil }

// anchorInput là tham số của anchor(bytes16, bytes32, uint32).
type anchorInput struct {
	group [16]byte
	root  [32]byte
	count uint32
}

// inputOf dựng tham số từ lô. Lô sai định dạng hoặc merkle_root không dựng đúng từ các lá là sự cố
// toàn vẹn: không gửi gốc sai lên chuỗi, nơi không sửa được.
func inputOf(b Batch) (anchorInput, error) {
	var in anchorInput
	gid, err := uuid.Parse(b.GroupID)
	if err != nil {
		return in, fmt.Errorf("%w: anchor_group_id %q không phải uuid", ErrIntegrity, b.GroupID)
	}
	in.group = gid // uuid.UUID là 16 byte theo thứ tự RFC 4122, đúng thứ tự PostgreSQL trả về
	if len(b.MerkleRoot) != len(in.root) {
		return in, fmt.Errorf("%w: merkle_root của lô %s dài %d byte", ErrIntegrity, b.GroupID, len(b.MerkleRoot))
	}
	copy(in.root[:], b.MerkleRoot)
	if len(b.Leaves) == 0 {
		return in, fmt.Errorf("%w: lô %s không có bản ghi", ErrIntegrity, b.GroupID)
	}
	hashes := make([][]byte, len(b.Leaves))
	for i, l := range b.Leaves {
		hashes[i] = l.RecordHash
	}
	root, err := merkle.Root(hashes)
	if err != nil {
		return in, fmt.Errorf("%w: %v", ErrIntegrity, err)
	}
	if !bytes.Equal(root, b.MerkleRoot) {
		return in, fmt.Errorf("%w: merkle_root của lô %s không khớp các bản ghi", ErrIntegrity, b.GroupID)
	}
	if uint64(len(b.Leaves)) > uint64(^uint32(0)) {
		return in, fmt.Errorf("%w: lô %s quá nhiều bản ghi", ErrIntegrity, b.GroupID)
	}
	in.count = uint32(len(b.Leaves))
	return in, nil
}

// Submit ghi lô lên hợp đồng và chờ biên nhận. Thứ tự: (1) lô đã có trên chuỗi thì không gửi lại;
// (2) giao dịch của lần trước còn trong pool thì chờ tiếp; (3) gửi giao dịch mới. Mỗi bước đều an
// toàn khi tiến trình dừng giữa chừng: lần sau bước (1) thấy lô đã ghi.
func (a *BesuAdapter) Submit(ctx context.Context, b Batch) (Receipt, error) {
	if !a.configured() {
		return Receipt{}, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	in, err := inputOf(b)
	if err != nil {
		return Receipt{}, err
	}
	if err := a.checkChain(ctx); err != nil {
		return Receipt{}, err
	}
	if rc, found, err := a.recorded(ctx, in); err != nil || found {
		return rc, err
	}
	if b.TxHash != nil {
		if rc, pending, err := a.inPool(ctx, common.HexToHash(*b.TxHash)); err != nil || pending {
			return rc, err
		}
	}
	hash, err := a.send(ctx, in)
	if errors.Is(err, errAlreadyRecorded) {
		// AnchorAlreadyRecorded: lô đã ghi với đúng gốc (bản sao khác gửi trước); đọc getAnchor, coi là đã ghi.
		rc, found, err := a.recorded(ctx, in)
		if err == nil && !found {
			err = errors.New("hợp đồng báo lô đã ghi nhưng getAnchor chưa thấy, thử lại sau")
		}
		return rc, err
	}
	if err != nil {
		return Receipt{}, err
	}
	return a.await(ctx, in, hash)
}

// Verify đọc getAnchor(anchorGroupId) và so với lô tại chỗ: nil khi khớp, ErrIntegrity khi lệch
// hoặc lô không có trên chuỗi.
func (a *BesuAdapter) Verify(ctx context.Context, b Batch) error {
	if !a.configured() {
		return fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	in, err := inputOf(b)
	if err != nil {
		return err
	}
	if b.ChainID != nil && *b.ChainID != a.cfg.ChainID.String() {
		// Lô ghi trên mạng khác cấu hình hiện tại (đổi mạng mà chưa di trú): không kết luận được.
		return fmt.Errorf("lô %s ghi trên chain %s, cấu hình là %s", b.GroupID, *b.ChainID, a.cfg.ChainID)
	}
	got, found, err := a.getAnchor(ctx, in.group)
	if err != nil {
		return err
	}
	if !found {
		return fmt.Errorf("%w: lô %s không có trên hợp đồng ghi mốc", ErrIntegrity, b.GroupID)
	}
	return compare(in, got)
}

func compare(in anchorInput, got anchorregistry.AnchorRegistryAnchor) error {
	if got.MerkleRoot != in.root {
		return fmt.Errorf("%w: merkle_root trên chuỗi của lô %x là %x, tại chỗ là %x", ErrIntegrity, in.group, got.MerkleRoot, in.root)
	}
	if got.EventCount != in.count {
		return fmt.Errorf("%w: event_count trên chuỗi của lô %x là %d, tại chỗ là %d", ErrIntegrity, in.group, got.EventCount, in.count)
	}
	return nil
}

// Health: healthy khi RPC trả đúng chain id và hợp đồng có mã; down khi không gọi được, sai chain hoặc
// mạng đứng (khối mới nhất cũ hơn 3 × BlockPeriod, quy tắc besu_validators_online, QT-AL7).
func (a *BesuAdapter) Health(ctx context.Context) Health {
	if !a.configured() {
		return HealthNotConnected
	}
	cctx, cancel := context.WithTimeout(ctx, a.cfg.CallTimeout)
	defer cancel()
	id, err := a.backend.ChainID(cctx)
	if err != nil || id.Cmp(a.cfg.ChainID) != 0 {
		return HealthDown
	}
	code, err := a.backend.CodeAt(cctx, a.cfg.Contract, nil)
	if err != nil {
		return HealthDown
	}
	if len(code) == 0 {
		return HealthDegraded
	}
	if stalled, err := a.headStale(cctx); err != nil || stalled {
		return HealthDown
	}
	return HealthHealthy
}

// checkChain từ chối gửi khi RPC trỏ sai mạng (lỗi cấu hình): lỗi tạm thời, lô nằm chờ.
func (a *BesuAdapter) checkChain(ctx context.Context) error {
	var id *big.Int
	err := a.retry(ctx, "eth_chainId", func(cctx context.Context) error {
		var err error
		id, err = a.backend.ChainID(cctx)
		return err
	})
	if err != nil {
		return err
	}
	if id.Cmp(a.cfg.ChainID) != 0 {
		a.logger.ErrorContext(ctx, "RPC sổ cái Besu trỏ sai mạng, lô nằm chờ",
			slog.String("chain_id_rpc", id.String()), slog.String("chain_id_cau_hinh", a.cfg.ChainID.String()))
		return fmt.Errorf("RPC trả chain id %s, cấu hình là %s", id, a.cfg.ChainID)
	}
	return nil
}

// getAnchor đọc một lô; found=false khi hợp đồng revert AnchorNotFound.
func (a *BesuAdapter) getAnchor(ctx context.Context, group [16]byte) (anchorregistry.AnchorRegistryAnchor, bool, error) {
	var out anchorregistry.AnchorRegistryAnchor
	found := true
	err := a.retry(ctx, "getAnchor", func(cctx context.Context) error {
		v, err := a.contract.GetAnchor(&bind.CallOpts{Context: cctx}, group)
		if err == nil {
			out = v
			return nil
		}
		if r, ok := decodeRevert(err); ok && r.Name == "AnchorNotFound" {
			found = false
			return nil
		}
		return err
	})
	return out, found, err
}

// recorded trả biên nhận khi lô đã có trên chuỗi với đúng gốc (lần gửi trước đã thành công, kể cả
// khi mất biên nhận); ErrIntegrity khi lô đã có với gốc hoặc số bản ghi khác.
func (a *BesuAdapter) recorded(ctx context.Context, in anchorInput) (Receipt, bool, error) {
	got, found, err := a.getAnchor(ctx, in.group)
	if err != nil || !found {
		return Receipt{}, false, err
	}
	if err := compare(in, got); err != nil {
		a.logger.ErrorContext(ctx, "lô đã ghi trên Besu với dữ liệu khác: sự cố toàn vẹn", slog.String("error", err.Error()))
		return Receipt{}, true, err
	}
	block := got.BlockNumber
	var txHash *string
	fctx, cancel := context.WithTimeout(ctx, a.cfg.CallTimeout)
	defer cancel()
	logs, err := a.contract.FilterAnchorRecorded(&bind.FilterOpts{Start: block, End: &block, Context: fctx},
		[][16]byte{in.group}, nil, nil)
	if err == nil {
		for logs.Next() {
			h := logs.Event.Raw.TxHash.Hex()
			txHash = &h
		}
		_ = logs.Close()
	}
	// Không đọc được sự kiện thì vẫn có số khối từ hợp đồng; tx_hash để trống, không bao giờ đặt giá trị giả.
	rc, err := a.depthReceipt(ctx, block, txHash)
	return rc, true, err
}

// depthReceipt trả confirmed khi khối chứa lô đã đủ độ sâu, ngược lại submitted.
func (a *BesuAdapter) depthReceipt(ctx context.Context, block uint64, txHash *string) (Receipt, error) {
	var head uint64
	if err := a.retry(ctx, "eth_blockNumber", func(cctx context.Context) error {
		var err error
		head, err = a.backend.BlockNumber(cctx)
		return err
	}); err != nil {
		return Receipt{}, err
	}
	chainID := a.cfg.ChainID.String()
	if head+1 < block+a.cfg.Confirmations {
		return Receipt{Status: StatusSubmitted, TxHash: txHash, ChainID: &chainID}, nil
	}
	if block > uint64(1<<63-1) {
		return Receipt{}, fmt.Errorf("số khối %d vượt int64", block)
	}
	bn := int64(block)
	return Receipt{Status: StatusConfirmed, TxHash: txHash, BlockNumber: &bn, ChainID: &chainID}, nil
}

// inPool cho biết giao dịch của lần gửi trước còn chờ trong pool (pending=true: chờ tiếp, không gửi
// giao dịch thứ hai). Giao dịch đã vào khối mà lô chưa có trên chuỗi (revert) hoặc đã rơi khỏi pool
// thì gửi lại.
func (a *BesuAdapter) inPool(ctx context.Context, hash common.Hash) (Receipt, bool, error) {
	pending := false
	err := a.retry(ctx, "eth_getTransactionByHash", func(cctx context.Context) error {
		_, isPending, err := a.backend.TransactionByHash(cctx, hash)
		if errors.Is(err, ethereum.NotFound) {
			return nil
		}
		pending = err == nil && isPending
		return err
	})
	if err != nil || !pending {
		return Receipt{}, false, err
	}
	h := hash.Hex()
	return Receipt{Status: StatusSubmitted, TxHash: &h}, true, nil
}

// send ký và gửi anchor(...). eth_estimateGas chạy trước nên revert của hợp đồng được phát hiện
// trước khi gửi, không tốn giao dịch.
func (a *BesuAdapter) send(ctx context.Context, in anchorInput) (common.Hash, error) {
	a.mu.Lock()
	defer a.mu.Unlock()
	var hash common.Hash
	err := a.retry(ctx, "anchor", func(cctx context.Context) error {
		nonce, err := a.backend.PendingNonceAt(cctx, a.from)
		if err != nil {
			return err
		}
		opts, err := bind.NewKeyedTransactorWithChainID(a.key, a.cfg.ChainID)
		if err != nil {
			return permanent{err}
		}
		opts.Context, opts.Nonce, opts.GasLimit = cctx, new(big.Int).SetUint64(nonce), a.cfg.GasLimit
		tx, err := a.contract.Anchor(opts, in.group, in.root, in.count)
		if err != nil {
			return err // lỗi nonce (bản sao khác dùng cùng khoá) là lỗi tạm thời: lần thử sau đọc lại nonce
		}
		hash = tx.Hash()
		return nil
	})
	if err == nil {
		return hash, nil
	}
	r, ok := decodeRevert(err)
	if !ok {
		return common.Hash{}, err
	}
	switch r.Name {
	case "AnchorAlreadyRecorded":
		return common.Hash{}, errAlreadyRecorded
	case "AnchorConflict", "MerkleRootAlreadyAnchored":
		a.logger.ErrorContext(ctx, "hợp đồng ghi mốc báo sự cố toàn vẹn", slog.String("revert", r.String()))
		return common.Hash{}, fmt.Errorf("%w: %s", ErrIntegrity, r)
	default:
		a.logger.ErrorContext(ctx, "hợp đồng ghi mốc từ chối giao dịch", slog.String("revert", r.String()))
		return common.Hash{}, fmt.Errorf("%w: %s", ErrRejected, r)
	}
}

// errAlreadyRecorded là tín hiệu nội bộ: lô đã ghi giữa lúc đọc và lúc gửi (bản sao khác gửi trước).
var errAlreadyRecorded = errors.New("AnchorAlreadyRecorded")

// await chờ biên nhận và độ sâu khối trong ReceiptTimeout. Hết hạn thì trả submitted kèm tx_hash.
func (a *BesuAdapter) await(ctx context.Context, in anchorInput, hash common.Hash) (Receipt, error) {
	h := hash.Hex()
	chainID := a.cfg.ChainID.String()
	submitted := Receipt{Status: StatusSubmitted, TxHash: &h, ChainID: &chainID}
	wctx, cancel := context.WithTimeout(ctx, a.cfg.ReceiptTimeout)
	defer cancel()
	tick := time.NewTicker(a.cfg.PollInterval)
	defer tick.Stop()
	var rcpt *types.Receipt
	for {
		cctx, ccancel := context.WithTimeout(wctx, a.cfg.CallTimeout)
		r, err := a.backend.TransactionReceipt(cctx, hash)
		ccancel()
		if err == nil && r != nil {
			rcpt = r
			if rcpt.Status != types.ReceiptStatusSuccessful {
				return a.afterRevert(ctx, in, h)
			}
			rc, err := a.depthReceipt(wctx, rcpt.BlockNumber.Uint64(), &h)
			if err == nil && rc.Status == StatusConfirmed {
				return a.confirmOnChain(ctx, in, rc)
			}
		}
		select {
		case <-wctx.Done():
			if ctx.Err() != nil {
				return Receipt{}, ctx.Err()
			}
			return submitted, nil
		case <-tick.C:
		}
	}
}

// confirmOnChain đọc lại lô vừa ghi để chắc dữ liệu trên chuỗi khớp trước khi báo confirmed.
func (a *BesuAdapter) confirmOnChain(ctx context.Context, in anchorInput, rc Receipt) (Receipt, error) {
	got, found, err := a.getAnchor(ctx, in.group)
	if err != nil {
		return Receipt{}, err
	}
	if !found {
		return Receipt{}, fmt.Errorf("%w: giao dịch %s thành công nhưng lô %x không có trên hợp đồng", ErrIntegrity, *rc.TxHash, in.group)
	}
	if err := compare(in, got); err != nil {
		return Receipt{}, err
	}
	return rc, nil
}

// afterRevert xử lý giao dịch vào khối nhưng bị revert: nếu lô đã có trên chuỗi (bản sao khác ghi
// trước) thì coi là đã ghi; ngược lại là hợp đồng từ chối.
func (a *BesuAdapter) afterRevert(ctx context.Context, in anchorInput, txHash string) (Receipt, error) {
	rc, found, err := a.recorded(ctx, in)
	if err != nil || found {
		return rc, err
	}
	a.logger.ErrorContext(ctx, "giao dịch ghi mốc bị revert khi vào khối", slog.String("tx_hash", txHash))
	return Receipt{}, fmt.Errorf("%w: giao dịch %s bị revert khi vào khối", ErrRejected, txHash)
}

// permanent bọc lỗi không thử lại trong vòng retry.
type permanent struct{ error }

func (p permanent) Unwrap() error { return p.error }

// retry chạy fn với thời hạn CallTimeout mỗi lần, thử lại theo RPCRetry khi lỗi mạng hoặc lỗi node
// (besu_retry). Revert của hợp đồng và lỗi permanent không thử lại.
func (a *BesuAdapter) retry(ctx context.Context, op string, fn func(context.Context) error) error {
	var err error
	for attempt := 0; ; attempt++ {
		cctx, cancel := context.WithTimeout(ctx, a.cfg.CallTimeout)
		err = fn(cctx)
		cancel()
		if err == nil {
			return nil
		}
		var p permanent
		if errors.As(err, &p) {
			return p.error
		}
		if _, ok := decodeRevert(err); ok || ctx.Err() != nil {
			return err
		}
		if attempt >= len(a.cfg.RPCRetry) {
			break
		}
		a.logger.WarnContext(ctx, "lỗi RPC sổ cái Besu, thử lại", slog.String("op", op),
			slog.Int("attempt", attempt+1), slog.String("error", err.Error()))
		t := time.NewTimer(a.cfg.RPCRetry[attempt])
		select {
		case <-ctx.Done():
			t.Stop()
			return ctx.Err()
		case <-t.C:
		}
	}
	return fmt.Errorf("RPC sổ cái Besu %s lỗi sau %d lần thử, lô nằm chờ: %w", op, len(a.cfg.RPCRetry)+1, err)
}

// String tiện cho nhật ký.
func (r revert) String() string {
	if len(r.Args) == 0 {
		return r.Name
	}
	return r.Name + fmt.Sprint(r.Args)
}
