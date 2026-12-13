package adminapi

import (
	"context"
	"encoding/hex"
	"log/slog"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/anchor"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// defaultAnchorTimeout là hạn của lời gọi đọc trạng thái ghi mốc khi Handler.AnchorTimeout chưa đặt.
//
// CẦN CHỐT: T2.10c-ANCHOR-READ-TIMEOUT — tài liệu chưa có hạn cho lời gọi đọc này; giá trị cấu hình
// GDDD_BLOCKCHAIN_ANCHOR_READ_TIMEOUT, mặc định đề xuất 2s.
const defaultAnchorTimeout = 2 * time.Second

// hasDecision: bản ghi đã có quyết định xử lý (QT-I5), tức đã có bản ghi nhật ký kèm ledger_record
// sync_error_resolution trong hộp thư ra.
func hasDecision(e store.SyncError) bool { return e.ResolutionAction != nil }

// anchorsFor tra trạng thái ghi mốc của các bản ghi đã có quyết định. Bản ghi chưa có quyết định
// không có trong kết quả (anchor null). Không đọc được blockchain-service thì kết quả rỗng (anchor
// null theo hợp đồng "không đọc được"), không chặn phản hồi. Quyết định đã có mà blockchain-service
// chưa nhận khoá thì pending: sự kiện ghi mốc còn trong hộp thư ra, cùng giao dịch với quyết định.
func (h *Handler) anchorsFor(ctx context.Context, rows []store.SyncError) map[string]*anchor.Ref {
	var ids []string
	for _, e := range rows {
		if hasDecision(e) {
			ids = append(ids, e.ID)
		}
	}
	if len(ids) == 0 || h.Anchors == nil {
		return nil
	}
	timeout := h.AnchorTimeout
	if timeout <= 0 {
		timeout = defaultAnchorTimeout
	}
	cctx, cancel := context.WithTimeout(ctx, timeout)
	defer cancel()
	got, err := h.Anchors.SyncErrorResolutions(cctx, ids)
	if err != nil {
		h.Logger.WarnContext(ctx, "không đọc được trạng thái ghi mốc, trả anchor null", slog.Any("err", err))
		return nil
	}
	out := make(map[string]*anchor.Ref, len(ids))
	for _, id := range ids {
		if ref, ok := got[id]; ok {
			out[id] = ref
		} else {
			out[id] = anchor.Pending()
		}
	}
	return out
}

// anchorDTO dựng AnchorRef (common.yaml) hoặc null. Chưa có lô trên lớp primary thì chỉ có status và
// các trường cho phép null; anchor_mode, network, anchor_role, cross_check_status (không nhận null)
// vắng mặt. Không bao giờ đặt giá trị giả.
func anchorDTO(ref *anchor.Ref) any {
	if ref == nil {
		return nil
	}
	out := map[string]any{"id": nil, "anchor_group_id": nil, "merkle_root": nil, "chain_id": nil, "tx_hash": nil,
		"block_number": nil, "event_count": nil, "status": ref.Status, "cross_checked_at": nil, "cross_check_note": nil,
		"submitted_at": nil, "confirmed_at": nil, "retry_count": nil, "last_error": nil}
	d := ref.Detail
	if d == nil {
		return out
	}
	out["id"], out["anchor_group_id"], out["anchor_mode"] = nullable(d.ID), nullable(d.GroupID), d.Mode
	out["network"], out["anchor_role"], out["cross_check_status"] = d.Network, d.Role, d.CrossCheck
	if len(d.MerkleRoot) > 0 {
		out["merkle_root"] = hex.EncodeToString(d.MerkleRoot)
	}
	out["chain_id"], out["tx_hash"] = strPtr(d.ChainID), strPtr(d.TxHash)
	if d.BlockNumber != nil {
		out["block_number"] = *d.BlockNumber
	}
	out["event_count"], out["retry_count"] = d.EventCount, d.RetryCount
	out["submitted_at"], out["confirmed_at"] = tsPtr(d.SubmittedAt), tsPtr(d.ConfirmedAt)
	return out
}
