// Package ledgerstatus tính trạng thái ba lớp sổ cái (LedgerStatus của
// contracts/openapi/blockchain-service.openapi.yaml, docs/04 QT-AL1–QT-AL7) một lần cho hai đường đọc:
// REST GET /api/v1/admin/ledger/status và gRPC AnchorService.GetLedgerStatus (QT-AL8, task T4.17). Hai đường
// cùng nguồn, cùng quy tắc; chỉ khác cách đóng gói (null ở REST ứng với trường vắng ở proto).
//
// Chỉ đọc. Không có tham số hay nhánh nào bật tắt ghi mốc (CLAUDE.md ràng buộc 6).
package ledgerstatus

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// StatsReader là phần store cần để tính số bản ghi chờ, lần ghi mốc gần nhất và chain ID.
type StatsReader interface {
	LedgerStats(ctx context.Context) (map[ledger.Network]store.LayerStats, store.UnbatchedStats, error)
}

// Reporter tính trạng thái các lớp theo hai khoá chọn lớp (Layers, đúng một primary) và hiện thực từng lớp.
type Reporter struct {
	Stats    StatsReader
	Registry *ledger.Registry
	Layers   []ledger.Layer
	Logger   *slog.Logger
}

// Layer là một phần tử LedgerLayerStatus. Con trỏ nil là null ở REST, trường vắng ở proto.
type Layer struct {
	Network ledger.Network
	// Role nil với lớp chưa có vai trò trong pha hiện tại (QT-AL2); khi đó Status = not_connected.
	Role             *ledger.Role
	Status           ledger.Health
	Consensus        *string
	ValidatorCount   *int
	LastAnchoredAt   *time.Time
	PendingCount     int64
	OldestPendingAt  *time.Time
	ChainID          *string
	ValidatorsOnline *int
}

// Snapshot là LedgerStatus: lớp primary, lớp ghi kép, nhãn pha và đúng ba lớp theo thứ tự anchor_network.
type Snapshot struct {
	Primary    ledger.Network
	Secondary  *ledger.Network
	PhaseLabel *string
	Layers     []Layer
}

// Primary là lớp đang là primary. Layers luôn có đúng một primary (ledger.Layers).
func Primary(layers []ledger.Layer) ledger.Network {
	for _, l := range layers {
		if l.Role == ledger.RolePrimary {
			return l.Network
		}
	}
	return ledger.NetworkLocalHashChain
}

// Secondary là lớp ghi kép; nil khi ledger_secondary_network = none (QT-AL4).
func Secondary(layers []ledger.Layer) *ledger.Network {
	for _, l := range layers {
		if l.Role == ledger.RoleSecondary {
			n := l.Network
			return &n
		}
	}
	return nil
}

// RoleOf là vai trò của một lớp ở pha hiện tại; nil khi lớp không được ghi.
func RoleOf(layers []ledger.Layer, n ledger.Network) *ledger.Role {
	for _, l := range layers {
		if l.Network == n {
			r := l.Role
			return &r
		}
	}
	return nil
}

// PhaseLabel suy nhãn pha của lộ trình từ hai khoá chọn lớp (docs/09 mục 9.6 bảng pha), chỉ để hiển thị; nil
// khi tổ hợp không ứng với pha nào trong bảng.
func PhaseLabel(layers []ledger.Layer) *string {
	secondary := Secondary(layers)
	label := ""
	switch p := Primary(layers); {
	case p == ledger.NetworkLocalHashChain && secondary == nil:
		label = "Phase 1"
	case p == ledger.NetworkLocalHashChain && *secondary == ledger.NetworkBesu:
		label = "Phase 2a"
	case p == ledger.NetworkBesu:
		label = "Phase 2b"
	case p == ledger.NetworkNDAChain:
		label = "Phase 3+"
	default:
		return nil
	}
	return &label
}

// Pending là số bản ghi chờ ghi mốc trên một lớp đang ghi: bản ghi trong các lô chưa xác nhận của lớp cộng
// bản ghi chưa vào lô nào (lô mới tạo sẽ có mặt trên mọi lớp đang ghi). Lớp không có vai trò trong pha hiện
// tại luôn 0 (QT-AL2).
func Pending(layers []ledger.Layer, n ledger.Network, st store.LayerStats, ub store.UnbatchedStats) (int64, *time.Time) {
	if RoleOf(layers, n) == nil {
		return 0, nil
	}
	oldest := st.OldestPending
	if ub.Oldest != nil && (oldest == nil || ub.Oldest.Before(*oldest)) {
		oldest = ub.Oldest
	}
	return st.PendingRecords + ub.Records, oldest
}

// Snapshot đọc trạng thái hiện tại của ba lớp.
func (r *Reporter) Snapshot(ctx context.Context) (Snapshot, error) {
	stats, ub, err := r.Stats.LedgerStats(ctx)
	if err != nil {
		return Snapshot{}, err
	}
	out := Snapshot{Primary: Primary(r.Layers), Secondary: Secondary(r.Layers), PhaseLabel: PhaseLabel(r.Layers),
		Layers: make([]Layer, 0, len(ledger.Networks))}
	for _, n := range ledger.Networks {
		l, err := r.layer(ctx, n, stats[n], ub)
		if err != nil {
			return Snapshot{}, err
		}
		out.Layers = append(out.Layers, l)
	}
	return out, nil
}

func (r *Reporter) layer(ctx context.Context, n ledger.Network, st store.LayerStats, ub store.UnbatchedStats) (Layer, error) {
	l := Layer{Network: n, Role: RoleOf(r.Layers, n), Status: ledger.HealthNotConnected, LastAnchoredAt: st.LastAnchored,
		ChainID: st.ChainID}
	if l.Role != nil {
		adapter, err := r.Registry.For(n)
		if err != nil {
			return Layer{}, fmt.Errorf("chọn hiện thực lớp sổ cái: %w", err)
		}
		l.Status = adapter.Health(ctx)
		if l.Status != ledger.HealthNotConnected {
			l.ValidatorsOnline = r.validatorsOnline(ctx, adapter)
		}
	}
	if l.Status != ledger.HealthNotConnected {
		l.Consensus, l.ValidatorCount = n.Consensus() // QT-AL5: null với lớp chưa kết nối
	}
	l.PendingCount, l.OldestPendingAt = Pending(r.Layers, n, st, ub)
	if n == ledger.NetworkLocalHashChain {
		l.ChainID = nil // QT-AP1: lớp 1 không có chain ID
	}
	return l, nil
}

// validatorsOnline đọc số validator đang ký khối của một lớp đã kết nối (T2.3c, QT-AL7; Besu theo
// besu_validators_online từ T5.5). nil khi hiện thực lớp không báo được (lớp 1, NDAChain), chưa cấu hình RPC
// vận hành, mạng đứng hoặc khi đọc lỗi; không suy từ validator_count.
func (r *Reporter) validatorsOnline(ctx context.Context, a ledger.Adapter) *int {
	vr, ok := a.(ledger.ValidatorReporter)
	if !ok {
		return nil
	}
	n, err := vr.ValidatorsOnline(ctx)
	if errors.Is(err, ledger.ErrNoOperatorRPC) {
		return nil // chưa cấu hình RPC vận hành (tuỳ chọn, CC-216): null, không phải lỗi
	}
	if err != nil || n < 0 {
		r.Logger.WarnContext(ctx, "không đọc được số validator đang ký khối",
			slog.String("network", string(a.Network())), slog.Any("err", err))
		return nil
	}
	return &n
}
