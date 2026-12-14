package contractmon

import (
	"context"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"

	"github.com/ethereum/go-ethereum/common"
	"github.com/google/uuid"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// ReconcileStore là phần store Reconciler dùng.
type ReconcileStore interface {
	ExistingGroups(ctx context.Context, network ledger.Network, ids []string) (map[string]bool, error)
}

// AlertSink ghi cảnh báo vào hộp thư ra của service (store.Store thoả). Đã có dòng cùng event_id thì
// không ghi lại.
type AlertSink interface {
	InsertOutboxOnce(ctx context.Context, e store.Outbox) (bool, error)
}

// reconcilePage là số lô hỏi mỗi lượt truy vấn blockchain_anchor.
const reconcilePage = 200

// UnknownAnchorAlertCode là alert_code của lô lạ trên hợp đồng ghi mốc (docs/09 mục 9.5).
const UnknownAnchorAlertCode = "ledger_unknown_anchor"

// alertEventName, alertEventVersion: sự kiện cảnh báo bảo mật đang phát (contracts/events, catalog_version 2).
const (
	alertEventName    = "security.alert_raised"
	alertEventVersion = 2
)

// Orphan là một lô có trên hợp đồng mà không có dòng blockchain_anchor tương ứng.
type Orphan struct {
	Seq     uint64
	GroupID string
}

// Reconciler đối chiếu ngược hợp đồng với blockchain_anchor (docs/runbooks/khoa-ghi-moc.md mục 2 "Khoá ký
// bị lộ", di-tru-ndachain.md mục 4 "Liệt kê lô"): lô có trên chuỗi mà không có dòng tương ứng là lô do
// tài khoản khác ghi, xử lý như sự cố an toàn thông tin (docs/09 mục 9.10).
//
// Mỗi lô lạ phát một security.alert_raised v2 alert_code ledger_unknown_anchor qua hộp thư ra (docs/09
// mục 9.5), event_id UUIDv5 cố định theo lô nên khởi động lại (con trỏ về 0) không sinh dòng audit_log
// thứ hai. Nhật ký kỹ thuật mức lỗi giữ nguyên bên cạnh cảnh báo. Alerts bắt buộc.
type Reconciler struct {
	Store  ReconcileStore
	Chain  Chain
	Alerts AlertSink
	Logger *slog.Logger

	next    uint64
	orphans map[uint64]string
	alerted map[string]bool
}

// UnknownAnchorEventID là event_id của cảnh báo ledger_unknown_anchor: UUID phiên bản 5, namespace
// NameSpaceURL, tên "ledger_unknown_anchor:<chain_id>:<địa chỉ hợp đồng>:<anchor_group_id>" (docs/09 mục
// 9.5): chain id thập phân, địa chỉ hex chữ thường có 0x, anchor_group_id uuid chữ thường có gạch.
func UnknownAnchorEventID(chainID string, contract common.Address, groupID string) (string, error) {
	g, err := uuid.Parse(groupID)
	if err != nil {
		return "", fmt.Errorf("anchor_group_id %q không phải uuid", groupID)
	}
	name := fmt.Sprintf("%s:%s:%s:%s", UnknownAnchorAlertCode, chainID, ledger.AddressHex(contract), g.String())
	return uuid.NewSHA1(uuid.NameSpaceURL, []byte(name)).String(), nil
}

// UnknownAnchorAlert dựng dòng hộp thư ra security.alert_raised v2 cho một lô lạ (docs/09 mục 9.5):
// occurred_at = anchoredAt của lô, aggregate audit_log/event_id, actor system, client_ip_hash null,
// không admin_unit_code.
func UnknownAnchorAlert(chainID string, contract common.Address, seq uint64, groupID string, info ledger.ContractAnchor) (store.Outbox, error) {
	id, err := UnknownAnchorEventID(chainID, contract, groupID)
	if err != nil {
		return store.Outbox{}, err
	}
	payload, err := json.Marshal(map[string]any{
		"alert_code": UnknownAnchorAlertCode, "actor_label": store.SystemActorLabel, "client_ip_hash": nil,
		"details": map[string]any{
			"network": string(ledger.NetworkBesu), "chain_id": chainID, "contract_address": ledger.AddressHex(contract), "seq": seq,
			"anchor_group_id": uuid.MustParse(groupID).String(), "merkle_root": hex.EncodeToString(info.MerkleRoot),
			"event_count": info.EventCount, "block_number": info.BlockNumber,
			"submitter_address": ledger.AddressHex(info.Submitter),
		},
	})
	if err != nil {
		return store.Outbox{}, err
	}
	ev := store.NewSystemEvent(alertEventName, "audit_log", id, info.AnchoredAt, payload)
	ev.ID, ev.EventVersion = id, alertEventVersion
	return ev, nil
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
	var errs []error
	for _, o := range out {
		r.Logger.ErrorContext(ctx, "lô trên hợp đồng ghi mốc không có dòng blockchain_anchor: có tài khoản khác ghi lên hợp đồng, "+
			"xử lý như sự cố an toàn thông tin (docs/09 mục 9.10)", slog.Uint64("seq", o.Seq), slog.String("anchor_group_id", o.GroupID),
			slog.String("contract", ledger.AddressHex(r.Chain.Contract())), slog.String("chain_id", r.Chain.ChainID().String()))
		if err := r.alert(ctx, o); err != nil {
			errs = append(errs, err)
		}
	}
	return out, errors.Join(errs...)
}

// alert phát cảnh báo ledger_unknown_anchor một lần cho mỗi lô lạ. Lỗi (đọc getAnchor, ghi hộp thư ra)
// thì lượt sau thử lại; lô vẫn được trả trong danh sách lô lạ.
func (r *Reconciler) alert(ctx context.Context, o Orphan) error {
	if r.Alerts == nil {
		return errors.New("đối chiếu ngược thiếu nơi ghi cảnh báo ledger_unknown_anchor")
	}
	if r.alerted == nil {
		r.alerted = map[string]bool{}
	}
	if r.alerted[o.GroupID] {
		return nil
	}
	chainID, contract := r.Chain.ChainID().String(), r.Chain.Contract()
	info, found, err := r.Chain.AnchorInfo(ctx, o.GroupID)
	if err != nil {
		return fmt.Errorf("đọc getAnchor lô lạ %s: %w", o.GroupID, err)
	}
	if !found {
		return fmt.Errorf("hợp đồng liệt kê lô lạ %s (seq %d) nhưng getAnchor không thấy, thử lại lượt sau", o.GroupID, o.Seq)
	}
	ev, err := UnknownAnchorAlert(chainID, contract, o.Seq, o.GroupID, info)
	if err != nil {
		return err
	}
	inserted, err := r.Alerts.InsertOutboxOnce(ctx, ev)
	if err != nil {
		return fmt.Errorf("ghi cảnh báo ledger_unknown_anchor lô %s: %w", o.GroupID, err)
	}
	r.alerted[o.GroupID] = true
	if inserted {
		r.Logger.ErrorContext(ctx, "đã phát cảnh báo ledger_unknown_anchor", slog.String("event_id", ev.ID),
			slog.String("anchor_group_id", o.GroupID), slog.Uint64("seq", o.Seq))
	}
	return nil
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
