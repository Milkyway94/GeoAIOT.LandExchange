package contractmon

import (
	"context"
	"log/slog"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

// ReconcileStore là phần store Reconciler dùng.
type ReconcileStore interface {
	ExistingGroups(ctx context.Context, network ledger.Network, ids []string) (map[string]bool, error)
}

// reconcilePage là số lô hỏi mỗi lượt truy vấn blockchain_anchor.
const reconcilePage = 200

// Orphan là một lô có trên hợp đồng mà không có dòng blockchain_anchor tương ứng.
type Orphan struct {
	Seq     uint64
	GroupID string
}

// Reconciler đối chiếu ngược hợp đồng với blockchain_anchor (docs/runbooks/khoa-ghi-moc.md mục 2 "Khoá ký
// bị lộ", di-tru-ndachain.md mục 4 "Liệt kê lô"): lô có trên chuỗi mà không có dòng tương ứng là lô do
// tài khoản khác ghi, xử lý như sự cố an toàn thông tin (docs/09 mục 9.10).
//
// Chưa có alert_code trong danh mục mã cảnh báo (docs/09 mục 9.5) cho trường hợp này, nên cảnh báo là
// nhật ký kỹ thuật mức lỗi (xem báo cáo T5.5, "Cần sửa hợp đồng").
type Reconciler struct {
	Store  ReconcileStore
	Chain  Chain
	Logger *slog.Logger

	next    uint64
	orphans map[uint64]string
}

// RunOnce đọc các lô mới từ lần trước (con trỏ trong bộ nhớ, bắt đầu từ 0 sau mỗi lần khởi động) và kiểm
// lại các lô thiếu đã thấy. Trả các lô còn thiếu dòng blockchain_anchor.
func (r *Reconciler) RunOnce(ctx context.Context) ([]Orphan, error) {
	if r.orphans == nil {
		r.orphans = map[uint64]string{}
	}
	count, err := r.Chain.AnchorCount(ctx)
	if err != nil {
		return nil, err
	}
	for r.next < count {
		end := min(r.next+reconcilePage, count)
		page := map[uint64]string{}
		for seq := r.next; seq < end; seq++ {
			id, err := r.Chain.AnchorGroupIDAt(ctx, seq)
			if err != nil {
				return nil, err
			}
			page[seq] = id
		}
		if err := r.check(ctx, page); err != nil {
			return nil, err
		}
		r.next = end
	}
	if err := r.check(ctx, r.orphans); err != nil {
		return nil, err
	}
	out := make([]Orphan, 0, len(r.orphans))
	for seq, id := range r.orphans {
		out = append(out, Orphan{Seq: seq, GroupID: id})
	}
	for _, o := range out {
		r.Logger.ErrorContext(ctx, "lô trên hợp đồng ghi mốc không có dòng blockchain_anchor: có tài khoản khác ghi lên hợp đồng, "+
			"xử lý như sự cố an toàn thông tin (docs/09 mục 9.10)", slog.Uint64("seq", o.Seq), slog.String("anchor_group_id", o.GroupID),
			slog.String("contract", ledger.AddressHex(r.Chain.Contract())), slog.String("chain_id", r.Chain.ChainID().String()))
	}
	return out, nil
}

// check cập nhật tập lô thiếu theo một nhóm seq → anchor_group_id.
func (r *Reconciler) check(ctx context.Context, page map[uint64]string) error {
	if len(page) == 0 {
		return nil
	}
	ids := make([]string, 0, len(page))
	for _, id := range page {
		ids = append(ids, id)
	}
	exists, err := r.Store.ExistingGroups(ctx, ledger.NetworkBesu, ids)
	if err != nil {
		return err
	}
	for seq, id := range page {
		if exists[id] {
			delete(r.orphans, seq)
		} else {
			r.orphans[seq] = id
		}
	}
	return nil
}
