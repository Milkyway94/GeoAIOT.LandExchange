// Package contractmon giám sát hợp đồng ghi mốc AnchorRegistry đang cấu hình trên lớp Besu (task T5.5,
// docs/runbooks/khoa-ghi-moc.md mục "Việc của service", docs/runbooks/di-tru-ndachain.md):
//
//   - Guard: kiểm hợp đồng ở GDDD_BESU_CONTRACT_ADDRESS có các lô Besu đã xác nhận trong
//     blockchain_anchor; không có lô nào thì đây là đổi địa chỉ hợp đồng (hoặc dựng lại mạng) trên môi
//     trường đã có lô: từ chối khởi động thay vì để Verify báo sai lệch toàn vẹn nhầm;
//   - AdminWatcher: đọc sự kiện quản trị của hợp đồng (deploy, thêm/bớt người ghi, chuyển quyền quản
//     trị), ghi mỗi sự kiện một dòng audit_log mã ledger.contract.* (docs/09 mục 9.5), khử trùng bằng
//     source_event_id UUIDv5;
//   - Reconciler: đối chiếu ngược, mọi lô liệt kê từ hợp đồng (anchorCount, anchorGroupIdAt) phải có
//     dòng blockchain_anchor tương ứng; lô lạ phát cảnh báo ledger_unknown_anchor (task T5.6).
//
// Không có nhánh nào tắt ghi mốc ở đây (CLAUDE.md ràng buộc 6): Guard chỉ chặn gửi lên một hợp đồng
// sai; lô nằm chờ, lớp 1 không bị ảnh hưởng.
package contractmon

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"math/big"
	"sync"
	"time"

	"github.com/ethereum/go-ethereum/common"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// ErrContractMismatch báo hợp đồng đang cấu hình không có các lô Besu đã ghi: cấu hình sai, không phải sự
// cố toàn vẹn.
var ErrContractMismatch = errors.New("hợp đồng ghi mốc đang cấu hình không chứa các lô Besu đã ghi")

// sampleSize là số lô Besu đã xác nhận gần nhất được kiểm trên hợp đồng lúc khởi động (đề xuất T5.5).
const sampleSize = 5

// Chain là phần chỉ đọc của đầu nối Besu mà gói này dùng (ledger.BesuAdapter thoả).
type Chain interface {
	ChainID() *big.Int
	Contract() common.Address
	AnchoredOnContract(ctx context.Context, groups []string) (map[string]bool, error)
	AnchorCount(ctx context.Context) (uint64, error)
	AnchorGroupIDAt(ctx context.Context, seq uint64) (string, error)
	SafeHead(ctx context.Context) (uint64, error)
	AdminEvents(ctx context.Context, from, to uint64) ([]ledger.AdminEvent, error)
	AnchorInfo(ctx context.Context, groupID string) (ledger.ContractAnchor, bool, error)
}

// GuardStore là phần store Guard dùng.
type GuardStore interface {
	RecentConfirmedGroups(ctx context.Context, network ledger.Network, chainID string, limit int) ([]string, error)
}

// Guard kiểm hợp đồng đang cấu hình.
type Guard struct {
	Store  GuardStore
	Chain  Chain
	Logger *slog.Logger

	mu      sync.Mutex
	ok      bool
	lastLog time.Time
}

// Check kiểm mẫu sampleSize lô Besu đã xác nhận gần nhất (cùng chain id cấu hình) trên hợp đồng đang cấu
// hình bằng isAnchored. Không lô nào có: ErrContractMismatch. Một phần thiếu: sự cố toàn vẹn (docs/09 mục
// 9.10), ghi nhật ký mức lỗi, không chặn (Verify và đối chiếu báo từng lô). Lỗi RPC: lỗi thường.
func (g *Guard) Check(ctx context.Context) error {
	chainID := g.Chain.ChainID().String()
	groups, err := g.Store.RecentConfirmedGroups(ctx, ledger.NetworkBesu, chainID, sampleSize)
	if err != nil {
		return err
	}
	if len(groups) == 0 {
		return nil // môi trường chưa có lô Besu nào trên chain này: đổi hợp đồng không ảnh hưởng lô cũ
	}
	present, err := g.Chain.AnchoredOnContract(ctx, groups)
	if err != nil {
		return err
	}
	var missing []string
	for _, id := range groups {
		if !present[id] {
			missing = append(missing, id)
		}
	}
	switch {
	case len(missing) == len(groups):
		return fmt.Errorf("%w: hợp đồng %s trên chain %s không có lô nào trong %d lô Besu đã xác nhận gần nhất "+
			"(ví dụ %s). Không đổi GDDD_BESU_CONTRACT_ADDRESS trên môi trường đã có lô khi service chưa có đầu nối "+
			"lưu trữ cho hợp đồng cũ (docs/runbooks/di-tru-ndachain.md mục 6, khoa-ghi-moc.md mục 4)",
			ErrContractMismatch, ledger.AddressHex(g.Chain.Contract()), chainID, len(groups), groups[0])
	case len(missing) > 0:
		g.Logger.ErrorContext(ctx, "lô Besu đã xác nhận không có trên hợp đồng ghi mốc: sự cố toàn vẹn, điều tra theo docs/09 mục 9.10",
			slog.Any("anchor_group_ids", missing), slog.String("contract", ledger.AddressHex(g.Chain.Contract())))
	}
	return nil
}

// guardLogEvery giới hạn tần suất nhật ký khi kiểm chưa đạt (vòng gửi gọi Ready mỗi chu kỳ).
const guardLogEvery = time.Minute

// Ready là điều kiện của vòng gửi Besu: đã kiểm đạt một lần thì luôn nil. Chưa đạt thì lô Besu nằm chờ
// (không gửi lên hợp đồng sai), lớp 1 không bị ảnh hưởng.
func (g *Guard) Ready(ctx context.Context) error {
	g.mu.Lock()
	defer g.mu.Unlock()
	if g.ok {
		return nil
	}
	err := g.Check(ctx)
	if err == nil {
		g.ok = true
		g.Logger.InfoContext(ctx, "hợp đồng ghi mốc Besu đang cấu hình chứa các lô đã ghi",
			slog.String("contract", ledger.AddressHex(g.Chain.Contract())))
		return nil
	}
	if time.Since(g.lastLog) >= guardLogEvery {
		g.lastLog = time.Now()
		lvl := slog.LevelWarn
		if errors.Is(err, ErrContractMismatch) {
			lvl = slog.LevelError
		}
		g.Logger.Log(ctx, lvl, "chưa gửi lô Besu: kiểm hợp đồng ghi mốc chưa đạt, lô nằm chờ", slog.String("error", err.Error()))
	}
	return err
}

// MarkChecked ghi nhận lần kiểm lúc khởi động đã đạt.
func (g *Guard) MarkChecked() {
	g.mu.Lock()
	g.ok = true
	g.mu.Unlock()
}
