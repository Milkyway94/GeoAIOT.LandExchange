package adminapi

import (
	"errors"
	"log/slog"
	"net/http"
	"strconv"
	"time"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Phân trang theo common.yaml Page, PageSize.
const (
	defaultPageSize = 20
	maxPageSize     = 100
)

func parsePage(r *http.Request) (page, size int, err error) {
	page, size = 1, defaultPageSize
	q := r.URL.Query()
	if v := q.Get("page"); v != "" {
		if page, err = strconv.Atoi(v); err != nil || page < 1 {
			return 0, 0, validation("page", "số nguyên từ 1")
		}
	}
	if v := q.Get("page_size"); v != "" {
		if size, err = strconv.Atoi(v); err != nil || size < 1 || size > maxPageSize {
			return 0, 0, validation("page_size", "số nguyên từ 1 đến 100")
		}
	}
	return page, size, nil
}

func (h *Handler) primaryNetwork() ledger.Network {
	for _, l := range h.Layers {
		if l.Role == ledger.RolePrimary {
			return l.Network
		}
	}
	return ledger.NetworkLocalHashChain // Layers luôn có đúng một primary (ledger.Layers)
}

func (h *Handler) roleOf(n ledger.Network) *ledger.Role {
	for _, l := range h.Layers {
		if l.Network == n {
			r := l.Role
			return &r
		}
	}
	return nil
}

// layerPending là số bản ghi chờ ghi mốc trên một lớp đang ghi: bản ghi trong các lô chưa xác nhận
// của lớp cộng bản ghi chưa vào lô nào (lô mới tạo sẽ có mặt trên mọi lớp đang ghi). Lớp không có
// vai trò trong pha hiện tại luôn 0 (QT-AL2).
func (h *Handler) layerPending(n ledger.Network, st store.LayerStats, ub store.UnbatchedStats) (int64, *time.Time) {
	if h.roleOf(n) == nil {
		return 0, nil
	}
	oldest := st.OldestPending
	if ub.Oldest != nil && (oldest == nil || ub.Oldest.Before(*oldest)) {
		oldest = ub.Oldest
	}
	return st.PendingRecords + ub.Records, oldest
}

func (h *Handler) listAnchors(w http.ResponseWriter, r *http.Request, c caller) {
	if !c.access.Has(access.PermAuditRead) {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	if err := onlyParams(r, "page", "page_size", "network"); err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	page, size, err := parsePage(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	var network *ledger.Network
	if v := r.URL.Query().Get("network"); v != "" {
		n, err := ledger.ParseNetwork(v)
		if err != nil {
			apperr.WriteHTTP(w, validation("network", "một trong local_hash_chain, besu, ndachain"), c.requestID)
			return
		}
		network = &n
	}
	ctx := r.Context()
	anchors, total, err := h.Store.ListAnchors(ctx, network, page, size)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc lô ghi mốc", err)
		return
	}
	stats, ub, err := h.Store.LedgerStats(ctx)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc tình trạng lớp sổ cái", err)
		return
	}
	pending := map[string]int64{}
	for _, n := range ledger.Networks {
		pending[string(n)], _ = h.layerPending(n, stats[n], ub)
	}
	data := make([]map[string]any, 0, len(anchors))
	for _, a := range anchors {
		data = append(data, anchorRefDTO(a))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": map[string]any{
		"page": page, "page_size": size, "total_items": total, "total_pages": (total + size - 1) / size,
		"primary_network": string(h.primaryNetwork()), "pending_by_network": pending}})
}

// phaseLabel suy nhãn pha của lộ trình từ hai khoá chọn lớp (docs/09 mục 9.6 bảng pha), chỉ để hiển
// thị; null khi tổ hợp không ứng với pha nào trong bảng.
func (h *Handler) phaseLabel() any {
	var secondary *ledger.Network
	for _, l := range h.Layers {
		if l.Role == ledger.RoleSecondary {
			n := l.Network
			secondary = &n
		}
	}
	switch p := h.primaryNetwork(); {
	case p == ledger.NetworkLocalHashChain && secondary == nil:
		return "Phase 1"
	case p == ledger.NetworkLocalHashChain && *secondary == ledger.NetworkBesu:
		return "Phase 2a"
	case p == ledger.NetworkBesu:
		return "Phase 2b"
	case p == ledger.NetworkNDAChain:
		return "Phase 3+"
	}
	return nil
}

func (h *Handler) ledgerStatus(w http.ResponseWriter, r *http.Request, c caller) {
	if !c.access.Has(access.PermAuditRead) {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	if err := onlyParams(r); err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	ctx := r.Context()
	stats, ub, err := h.Store.LedgerStats(ctx)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc tình trạng lớp sổ cái", err)
		return
	}
	layers := make([]map[string]any, 0, len(ledger.Networks))
	var secondary any
	for _, n := range ledger.Networks {
		st := stats[n]
		role := h.roleOf(n)
		status := ledger.HealthNotConnected
		var roleOut, online any
		if role != nil {
			roleOut = string(*role)
			adapter, err := h.Registry.For(n)
			if err != nil {
				h.fail(ctx, w, c.requestID, "chọn hiện thực lớp sổ cái", err)
				return
			}
			status = adapter.Health(ctx)
			if status != ledger.HealthNotConnected {
				online = h.validatorsOnline(r, adapter)
			}
			if *role == ledger.RoleSecondary {
				secondary = string(n)
			}
		}
		consensus, validators := n.Consensus()
		if status == ledger.HealthNotConnected {
			consensus, validators = nil, nil // QT-AL5: null với lớp chưa kết nối
		}
		pending, oldest := h.layerPending(n, st, ub)
		chainID := st.ChainID
		if n == ledger.NetworkLocalHashChain {
			chainID = nil // QT-AP1: lớp 1 không có chain ID
		}
		layers = append(layers, map[string]any{"network": string(n), "role": roleOut, "status": string(status),
			"consensus": consensus, "validator_count": validators, "last_anchored_at": tsPtr(st.LastAnchored),
			"pending_count": pending, "oldest_pending_at": tsPtr(oldest), "chain_id": chainID,
			"validators_online": online})
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": map[string]any{
		"primary_network": string(h.primaryNetwork()), "secondary_network": secondary, "phase_label": h.phaseLabel(),
		"layers": layers}})
}

// validatorsOnline đọc số validator đang ký khối của một lớp đã kết nối (T2.3c, QT-AL7; Besu theo
// besu_validators_online từ T5.5). null khi hiện thực lớp không báo được (lớp 1, NDAChain), chưa cấu hình RPC
// vận hành, mạng đứng hoặc khi đọc lỗi; không suy từ validator_count.
func (h *Handler) validatorsOnline(r *http.Request, a ledger.Adapter) any {
	vr, ok := a.(ledger.ValidatorReporter)
	if !ok {
		return nil
	}
	n, err := vr.ValidatorsOnline(r.Context())
	if errors.Is(err, ledger.ErrNoOperatorRPC) {
		return nil // chưa cấu hình RPC vận hành (tuỳ chọn, CC-216): null, không phải lỗi
	}
	if err != nil || n < 0 {
		h.Logger.WarnContext(r.Context(), "không đọc được số validator đang ký khối",
			slog.String("network", string(a.Network())), slog.Any("err", err))
		return nil
	}
	return n
}
