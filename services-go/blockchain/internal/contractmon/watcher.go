package contractmon

import (
	"context"
	"encoding/json"
	"fmt"
	"log/slog"
	"strings"

	"github.com/ethereum/go-ethereum/common"
	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Dòng audit_log của thao tác quản trị hợp đồng (docs/09 mục 9.5, đề xuất T5.4): category config_change,
// actor_kind system, target_type anchor_contract. Không ghi mốc riêng (CẦN CHỐT: CC-218).
const (
	contractCategory   = "config_change"
	contractTargetType = "anchor_contract"
	contractSource     = "blockchain-service"
)

var contractLabels = map[ledger.AdminEventKind]string{
	ledger.AdminDeploy:        "Triển khai hợp đồng ghi mốc",
	ledger.AdminWriterAdd:     "Cấp quyền ghi cho tài khoản ký ghi mốc",
	ledger.AdminWriterRemove:  "Thu quyền ghi của tài khoản ký ghi mốc",
	ledger.AdminTransferStart: "Đề cử chuyển quyền quản trị hợp đồng ghi mốc",
	ledger.AdminTransferDone:  "Nhận quyền quản trị hợp đồng ghi mốc",
}

// subjectField là tham số sự kiện chứa địa chỉ bị tác động.
var subjectField = map[ledger.AdminEventKind]string{
	ledger.AdminDeploy:        "new_admin",
	ledger.AdminWriterAdd:     "writer",
	ledger.AdminWriterRemove:  "writer",
	ledger.AdminTransferStart: "pending_admin",
	ledger.AdminTransferDone:  "new_admin",
}

// SourceEventID là UUID phiên bản 5 của "<chain_id>:<địa chỉ hợp đồng>:<tx_hash>:<log_index>" (docs/09 mục
// 9.5): chain id thập phân, địa chỉ và tx_hash hex chữ thường có 0x, log_index thập phân.
// CẦN CHỐT: T5.5-UUIDV5-NAMESPACE — tài liệu không nêu namespace; dùng NameSpaceURL của RFC 4122.
func SourceEventID(chainID string, contract common.Address, txHash common.Hash, logIndex uint) string {
	name := fmt.Sprintf("%s:%s:%s:%d", chainID, ledger.AddressHex(contract), strings.ToLower(txHash.Hex()), logIndex)
	return uuid.NewSHA1(uuid.NameSpaceURL, []byte(name)).String()
}

// AuditRow dựng dòng audit_log của một sự kiện quản trị. occurred_at là thời điểm khối (cố định cho mọi
// lần đọc lại, nên ON CONFLICT (source_event_id, occurred_at) cũng khử trùng khi hai bản sao cùng ghi).
// target_id để trống: cột là uuid, không chứa được địa chỉ hợp đồng; địa chỉ ở target_label và details.
func AuditRow(chainID string, contract common.Address, ev ledger.AdminEvent) (canon.AuditRow, error) {
	label, ok := contractLabels[ev.Kind]
	if !ok {
		return canon.AuditRow{}, fmt.Errorf("loại sự kiện quản trị không hỗ trợ: %q", ev.Kind)
	}
	details := map[string]any{
		"network": string(ledger.NetworkBesu), "chain_id": chainID, "contract_address": ledger.AddressHex(contract),
		"tx_hash": strings.ToLower(ev.TxHash.Hex()), "block_number": ev.Block, "log_index": ev.LogIndex,
		"event_name": ev.EventName, "caller_address": nil, "subject_address": nil,
	}
	if ev.Sender != (common.Address{}) {
		details["caller_address"] = ledger.AddressHex(ev.Sender)
	}
	if a, ok := ev.Fields[subjectField[ev.Kind]]; ok {
		details["subject_address"] = ledger.AddressHex(a)
	}
	params := map[string]string{}
	for k, v := range ev.Fields {
		params[k] = ledger.AddressHex(v)
	}
	details["event_args"] = params
	raw, err := json.Marshal(details)
	if err != nil {
		return canon.AuditRow{}, err
	}
	if raw, err = canon.Normalize(raw); err != nil {
		return canon.AuditRow{}, err
	}
	sid := SourceEventID(chainID, contract, ev.TxHash, ev.LogIndex)
	tt, tl := contractTargetType, ledger.AddressHex(contract)
	return canon.AuditRow{ID: kafka.NewEventID(), OccurredAt: ev.BlockTime, Category: contractCategory,
		ActionCode: store.ContractActionPrefix + string(ev.Kind), ActionLabel: label, ActorKind: string(kafka.ActorSystem),
		ActorLabel: store.SystemActorLabel, TargetType: &tt, TargetLabel: &tl, Result: "success",
		SourceService: contractSource, SourceEventID: &sid, Details: raw, AnchorMode: string(ledger.ModeBatch)}, nil
}

// WatchStore là phần store AdminWatcher dùng.
type WatchStore interface {
	LastContractEventBlock(ctx context.Context, chainID, contract string) (uint64, bool, error)
	RecordAudit(ctx context.Context, row canon.AuditRow, entry *store.ChainEntry, layers []ledger.Layer) (store.AuditOutcome, error)
}

// logChunk là số khối mỗi lần eth_getLogs, dưới giới hạn --rpc-max-logs-range mặc định 5000 của Besu.
const logChunk = 1000

// AdminWatcher ghi sự kiện quản trị của hợp đồng vào audit_log.
type AdminWatcher struct {
	Store WatchStore
	Chain Chain
	// DeployBlock là khối deploy hợp đồng (GDDD_BESU_CONTRACT_DEPLOY_BLOCK); đọc từ khối này ở lần đầu.
	DeployBlock uint64
	Logger      *slog.Logger

	next    uint64
	started bool
}

// RunOnce đọc sự kiện từ khối kế tiếp tới khối đã đủ độ sâu xác nhận, ghi mỗi sự kiện một dòng (khử trùng).
// Lần đầu bắt đầu từ khối của dòng ledger.contract.* mới nhất đã ghi (đọc lại khối đó, khử trùng lo
// phần trùng) hoặc từ DeployBlock. Trả số dòng mới.
func (w *AdminWatcher) RunOnce(ctx context.Context) (int, error) {
	chainID := w.Chain.ChainID().String()
	contract := w.Chain.Contract()
	if !w.started {
		last, ok, err := w.Store.LastContractEventBlock(ctx, chainID, ledger.AddressHex(contract))
		if err != nil {
			return 0, err
		}
		w.next = w.DeployBlock
		if ok && last > w.next {
			w.next = last
		}
		w.started = true
	}
	safe, err := w.Chain.SafeHead(ctx)
	if err != nil {
		return 0, err
	}
	written := 0
	for from := w.next; from <= safe; {
		to := min(from+logChunk-1, safe)
		events, err := w.Chain.AdminEvents(ctx, from, to)
		if err != nil {
			return written, err
		}
		for _, ev := range events {
			row, err := AuditRow(chainID, contract, ev)
			if err != nil {
				return written, err
			}
			out, err := w.Store.RecordAudit(ctx, row, nil, nil)
			if err != nil {
				return written, fmt.Errorf("ghi audit_log %s (tx %s): %w", row.ActionCode, ev.TxHash.Hex(), err)
			}
			if !out.Duplicate {
				written++
				w.Logger.InfoContext(ctx, "đã ghi nhật ký thao tác quản trị hợp đồng ghi mốc",
					slog.String("action_code", row.ActionCode), slog.String("tx_hash", ev.TxHash.Hex()),
					slog.Uint64("block", ev.Block))
			}
		}
		w.next = to + 1
		from = to + 1
	}
	return written, nil
}
