package adminapi

import (
	"net/http"
	"strconv"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/ledgerstatus"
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

func (h *Handler) primaryNetwork() ledger.Network { return ledgerstatus.Primary(h.Layers) }

// reporter tính trạng thái lớp cùng nguồn với gRPC AnchorService.GetLedgerStatus (QT-AL8).
func (h *Handler) reporter() *ledgerstatus.Reporter {
	return &ledgerstatus.Reporter{Stats: h.Store, Registry: h.Registry, Layers: h.Layers, Logger: h.Logger}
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
		pending[string(n)], _ = ledgerstatus.Pending(h.Layers, n, stats[n], ub)
	}
	data := make([]map[string]any, 0, len(anchors))
	for _, a := range anchors {
		data = append(data, anchorRefDTO(a))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": map[string]any{
		"page": page, "page_size": size, "total_items": total, "total_pages": (total + size - 1) / size,
		"primary_network": string(h.primaryNetwork()), "pending_by_network": pending}})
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
	snap, err := h.reporter().Snapshot(ctx)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc tình trạng lớp sổ cái", err)
		return
	}
	layers := make([]map[string]any, 0, len(snap.Layers))
	for _, l := range snap.Layers {
		var role any
		if l.Role != nil {
			role = string(*l.Role)
		}
		layers = append(layers, map[string]any{"network": string(l.Network), "role": role, "status": string(l.Status),
			"consensus": nullable(l.Consensus), "validator_count": nullable(l.ValidatorCount),
			"last_anchored_at": tsPtr(l.LastAnchoredAt), "pending_count": l.PendingCount,
			"oldest_pending_at": tsPtr(l.OldestPendingAt), "chain_id": nullable(l.ChainID),
			"validators_online": nullable(l.ValidatorsOnline)})
	}
	var secondary any
	if snap.Secondary != nil {
		secondary = string(*snap.Secondary)
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": map[string]any{
		"primary_network": string(snap.Primary), "secondary_network": secondary,
		"phase_label": nullable(snap.PhaseLabel), "layers": layers}})
}

// nullable đổi con trỏ nil sang null JSON (con trỏ kiểu cụ thể nil trong any không là null).
func nullable[T any](p *T) any {
	if p == nil {
		return nil
	}
	return *p
}
