package ledger

import (
	"context"
	"errors"
	"fmt"
	"math/big"
	"strings"
	"time"

	ethereum "github.com/ethereum/go-ethereum"
	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/core/types"
	"github.com/google/uuid"
)

// Phần chỉ đọc của đầu nối Besu dùng cho vận hành (task T5.5): kiểm hợp đồng đang cấu hình có các lô
// đã ghi, liệt kê lô trên hợp đồng để đối chiếu ngược, đọc sự kiện quản trị của hợp đồng. Không gửi
// giao dịch, không dùng khoá ký.

// ChainID trả chain id cấu hình (nil khi chưa cấu hình).
func (a *BesuAdapter) ChainID() *big.Int {
	if !a.configured() {
		return nil
	}
	return new(big.Int).Set(a.cfg.ChainID)
}

// Contract trả địa chỉ hợp đồng cấu hình.
func (a *BesuAdapter) Contract() common.Address {
	if !a.configured() {
		return common.Address{}
	}
	return a.cfg.Contract
}

// Configured cho biết đầu nối đã có RPC, hợp đồng, khoá ký.
func (a *BesuAdapter) Configured() bool { return a.configured() }

// AnchoredOnContract trả với mỗi anchor_group_id (uuid) có trên hợp đồng đang cấu hình hay không
// (isAnchored). Địa chỉ không có mã hợp đồng thì mọi lô là không có. Lỗi mạng trả lỗi thường.
func (a *BesuAdapter) AnchoredOnContract(ctx context.Context, groups []string) (map[string]bool, error) {
	if !a.configured() {
		return nil, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	if err := a.checkChain(ctx); err != nil {
		return nil, err
	}
	var code []byte
	if err := a.retry(ctx, "eth_getCode", func(cctx context.Context) error {
		var err error
		code, err = a.backend.CodeAt(cctx, a.cfg.Contract, nil)
		return err
	}); err != nil {
		return nil, err
	}
	out := make(map[string]bool, len(groups))
	for _, g := range groups {
		if len(code) == 0 {
			out[g] = false
			continue
		}
		id, err := uuid.Parse(g)
		if err != nil {
			return nil, fmt.Errorf("anchor_group_id %q không phải uuid", g)
		}
		var found bool
		if err := a.retry(ctx, "isAnchored", func(cctx context.Context) error {
			var err error
			found, err = a.contract.IsAnchored(&bind.CallOpts{Context: cctx}, id)
			return err
		}); err != nil {
			return nil, err
		}
		out[g] = found
	}
	return out, nil
}

// AnchorCount trả số lô trên hợp đồng (anchorCount).
func (a *BesuAdapter) AnchorCount(ctx context.Context) (uint64, error) {
	if !a.configured() {
		return 0, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	var n uint64
	err := a.retry(ctx, "anchorCount", func(cctx context.Context) error {
		var err error
		n, err = a.contract.AnchorCount(&bind.CallOpts{Context: cctx})
		return err
	})
	return n, err
}

// AnchorGroupIDAt trả anchor_group_id (uuid dạng chuỗi) của lô thứ seq trên hợp đồng (anchorGroupIdAt).
func (a *BesuAdapter) AnchorGroupIDAt(ctx context.Context, seq uint64) (string, error) {
	if !a.configured() {
		return "", fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	var g [16]byte
	err := a.retry(ctx, "anchorGroupIdAt", func(cctx context.Context) error {
		var err error
		g, err = a.contract.AnchorGroupIdAt(&bind.CallOpts{Context: cctx}, seq)
		return err
	})
	if err != nil {
		return "", err
	}
	return uuid.UUID(g).String(), nil
}

// ContractAnchor là một lô đọc bằng getAnchor trên hợp đồng đang cấu hình.
type ContractAnchor struct {
	Seq         uint64
	MerkleRoot  []byte
	EventCount  uint32
	BlockNumber uint64
	// AnchoredAt là thời điểm khối ghi lô (block.timestamp), UTC.
	AnchoredAt time.Time
	Submitter  common.Address
}

// AnchorInfo đọc lô anchor_group_id (uuid) bằng getAnchor; found=false khi hợp đồng báo AnchorNotFound.
func (a *BesuAdapter) AnchorInfo(ctx context.Context, groupID string) (ContractAnchor, bool, error) {
	if !a.configured() {
		return ContractAnchor{}, false, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	id, err := uuid.Parse(groupID)
	if err != nil {
		return ContractAnchor{}, false, fmt.Errorf("anchor_group_id %q không phải uuid", groupID)
	}
	got, found, err := a.getAnchor(ctx, id)
	if err != nil || !found {
		return ContractAnchor{}, found, err
	}
	root := got.MerkleRoot
	return ContractAnchor{Seq: got.Seq, MerkleRoot: root[:], EventCount: got.EventCount, BlockNumber: got.BlockNumber,
		AnchoredAt: time.Unix(int64(got.AnchoredAt), 0).UTC(), Submitter: got.Submitter}, true, nil
}

// SafeHead trả số khối cao nhất đã đủ độ sâu xác nhận cấu hình (khối mới nhất trừ Confirmations - 1).
func (a *BesuAdapter) SafeHead(ctx context.Context) (uint64, error) {
	if !a.configured() {
		return 0, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	var head uint64
	if err := a.retry(ctx, "eth_blockNumber", func(cctx context.Context) error {
		var err error
		head, err = a.backend.BlockNumber(cctx)
		return err
	}); err != nil {
		return 0, err
	}
	if head+1 < a.cfg.Confirmations {
		return 0, errors.New("chuỗi chưa đủ khối")
	}
	return head + 1 - a.cfg.Confirmations, nil
}

// AdminEventKind là loại thao tác quản trị hợp đồng, đặt tên theo hậu tố mã thao tác ledger.contract.*
// (docs/09 mục 9.5, đề xuất T5.4).
type AdminEventKind string

// Năm loại thao tác quản trị hợp đồng ghi mốc.
const (
	AdminDeploy        AdminEventKind = "deploy"
	AdminWriterAdd     AdminEventKind = "writer_add"
	AdminWriterRemove  AdminEventKind = "writer_remove"
	AdminTransferStart AdminEventKind = "admin_transfer_start"
	AdminTransferDone  AdminEventKind = "admin_transfer_accept"
)

// AdminEvent là một sự kiện quản trị của hợp đồng ghi mốc đọc từ chuỗi. Chỉ có địa chỉ tài khoản
// chuỗi khối, không có dữ liệu cá nhân.
type AdminEvent struct {
	Kind      AdminEventKind
	EventName string
	TxHash    common.Hash
	LogIndex  uint
	Block     uint64
	BlockTime time.Time
	// Sender là tài khoản gửi giao dịch (người gọi); zero khi không đọc được giao dịch.
	Sender common.Address
	// Fields là tham số của sự kiện theo tên trong ABI (writer, by, current_admin, ...).
	Fields map[string]common.Address
}

var adminEventNames = []string{"WriterAdded", "WriterRemoved", "AdminTransferStarted", "AdminTransferred"}

// AdminEvents đọc sự kiện quản trị của hợp đồng trong khoảng khối [from, to], theo thứ tự khối và
// log_index. AdminTransferred có previousAdmin bằng 0 là sự kiện của hàm tạo, tức deploy.
func (a *BesuAdapter) AdminEvents(ctx context.Context, from, to uint64) ([]AdminEvent, error) {
	if !a.configured() {
		return nil, fmt.Errorf("%w: %s", ErrNotConfigured, NetworkBesu)
	}
	parsed := parsedABI()
	if parsed == nil {
		return nil, errors.New("ABI AnchorRegistry không đọc được")
	}
	topics := make([]common.Hash, 0, len(adminEventNames))
	for _, n := range adminEventNames {
		topics = append(topics, parsed.Events[n].ID)
	}
	q := ethereum.FilterQuery{FromBlock: new(big.Int).SetUint64(from), ToBlock: new(big.Int).SetUint64(to),
		Addresses: []common.Address{a.cfg.Contract}, Topics: [][]common.Hash{topics}}
	var logs []types.Log
	if err := a.retry(ctx, "eth_getLogs", func(cctx context.Context) error {
		var err error
		logs, err = a.backend.FilterLogs(cctx, q)
		return err
	}); err != nil {
		return nil, err
	}
	times := map[uint64]time.Time{}
	senders := map[common.Hash]common.Address{}
	out := make([]AdminEvent, 0, len(logs))
	for _, l := range logs {
		if l.Removed {
			continue
		}
		ev, err := a.parseAdminLog(l)
		if err != nil {
			return nil, err
		}
		if ev.BlockTime, err = a.blockTime(ctx, l.BlockNumber, times); err != nil {
			return nil, err
		}
		ev.Sender = a.sender(ctx, l.TxHash, senders)
		out = append(out, ev)
	}
	return out, nil
}

func (a *BesuAdapter) parseAdminLog(l types.Log) (AdminEvent, error) {
	ev := AdminEvent{TxHash: l.TxHash, LogIndex: l.Index, Block: l.BlockNumber}
	parsed := parsedABI()
	switch l.Topics[0] {
	case parsed.Events["WriterAdded"].ID:
		e, err := a.contract.ParseWriterAdded(l)
		if err != nil {
			return ev, err
		}
		ev.Kind, ev.EventName, ev.Fields = AdminWriterAdd, "WriterAdded", map[string]common.Address{"writer": e.Writer, "by": e.By}
	case parsed.Events["WriterRemoved"].ID:
		e, err := a.contract.ParseWriterRemoved(l)
		if err != nil {
			return ev, err
		}
		ev.Kind, ev.EventName, ev.Fields = AdminWriterRemove, "WriterRemoved", map[string]common.Address{"writer": e.Writer, "by": e.By}
	case parsed.Events["AdminTransferStarted"].ID:
		e, err := a.contract.ParseAdminTransferStarted(l)
		if err != nil {
			return ev, err
		}
		ev.Kind, ev.EventName = AdminTransferStart, "AdminTransferStarted"
		ev.Fields = map[string]common.Address{"current_admin": e.CurrentAdmin, "pending_admin": e.PendingAdmin}
	case parsed.Events["AdminTransferred"].ID:
		e, err := a.contract.ParseAdminTransferred(l)
		if err != nil {
			return ev, err
		}
		ev.Kind, ev.EventName = AdminTransferDone, "AdminTransferred"
		if e.PreviousAdmin == (common.Address{}) {
			ev.Kind = AdminDeploy // hàm tạo: AdminTransferred(address(0), initialAdmin)
		}
		ev.Fields = map[string]common.Address{"previous_admin": e.PreviousAdmin, "new_admin": e.NewAdmin}
	default:
		return ev, fmt.Errorf("sự kiện không thuộc nhóm quản trị: %s", l.Topics[0].Hex())
	}
	return ev, nil
}

func (a *BesuAdapter) blockTime(ctx context.Context, block uint64, cache map[uint64]time.Time) (time.Time, error) {
	if t, ok := cache[block]; ok {
		return t, nil
	}
	var h *types.Header
	if err := a.retry(ctx, "eth_getBlockByNumber", func(cctx context.Context) error {
		var err error
		h, err = a.backend.HeaderByNumber(cctx, new(big.Int).SetUint64(block))
		return err
	}); err != nil {
		return time.Time{}, err
	}
	if h.Time > uint64(1<<62) {
		return time.Time{}, fmt.Errorf("thời điểm khối %d không hợp lệ", block)
	}
	t := time.Unix(int64(h.Time), 0).UTC()
	cache[block] = t
	return t, nil
}

// sender đọc tài khoản gửi giao dịch; không đọc được thì trả zero (dòng nhật ký vẫn ghi, chỉ thiếu
// người gọi, không đặt giá trị giả).
func (a *BesuAdapter) sender(ctx context.Context, hash common.Hash, cache map[common.Hash]common.Address) common.Address {
	if s, ok := cache[hash]; ok {
		return s
	}
	var tx *types.Transaction
	err := a.retry(ctx, "eth_getTransactionByHash", func(cctx context.Context) error {
		var err error
		tx, _, err = a.backend.TransactionByHash(cctx, hash)
		return err
	})
	var s common.Address
	if err == nil && tx != nil {
		if from, err := types.Sender(types.LatestSignerForChainID(a.cfg.ChainID), tx); err == nil {
			s = from
		}
	}
	cache[hash] = s
	return s
}

// AddressHex là dạng chữ thường có tiền tố 0x của địa chỉ, dùng thống nhất trong nhật ký và khoá khử trùng.
func AddressHex(a common.Address) string { return strings.ToLower(a.Hex()) }
