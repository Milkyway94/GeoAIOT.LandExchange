// Package anchor đọc trạng thái ghi mốc sổ cái của bản ghi quyết định xử lý lỗi đồng bộ
// (ledger_record_type sync_error_resolution, record_id = sync_error_queue.resolution_audit_log_id,
// tức id dòng nhật ký quyết định theo docs/04 QT-I9 từ task T2.C6) qua
// AnchorService.BatchGetRecordAnchorStatus của blockchain-service, để dựng SyncError.anchor
// (contracts/openapi/integration-gateway.openapi.yaml, task T2.C3).
//
// Gói chỉ ĐỌC. Đường ghi mốc là audit.entry_recorded kèm ledger_record trong hộp thư ra, cùng giao
// dịch với phán quyết (docs/02 ADR-006); gói này không có đường nào bỏ qua hay thay thế bước đó.
// Không bao giờ dựng mã giả (CLAUDE.md ràng buộc 6): trường lớp sổ cái không có trong phản hồi thì
// để trống; bản ghi chưa vào lô thì chỉ có Status = pending.
package anchor

import (
	"context"
	"fmt"
	"strings"
	"time"

	"google.golang.org/grpc"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
)

// MaxBatch là số khoá tối đa một lời gọi BatchGetRecordAnchorStatus (anchor_service.proto).
const MaxBatch = 100

// StatusPending là AnchorStatus của bản ghi đã quyết định mà lớp primary chưa xác nhận.
const StatusPending = "pending"

// Detail là một lô ghi mốc trên lớp primary (một dòng blockchain_anchor), giá trị enum theo
// common.yaml (AnchorNetwork, AnchorRole, AnchorStatus, AnchorCrossCheckStatus).
type Detail struct {
	ID          string
	GroupID     string
	Mode        string
	Network     string
	Role        string
	Status      string
	CrossCheck  string
	MerkleRoot  []byte
	EventCount  int32
	ChainID     *string
	TxHash      *string
	BlockNumber *int64
	SubmittedAt *time.Time
	ConfirmedAt *time.Time
	RetryCount  int32
}

// Ref là trạng thái ghi mốc của một bản ghi quyết định. Detail nil khi bản ghi chưa thuộc lô nào
// trên lớp primary (Status = pending hoặc trạng thái primary do blockchain-service trả).
type Ref struct {
	Status string
	Detail *Detail
}

// Pending là Ref của quyết định đã ghi (sự kiện đang trong hộp thư ra hoặc hàng đợi bền của
// blockchain-service) mà chưa vào lô ghi mốc nào.
func Pending() *Ref { return &Ref{Status: StatusPending} }

// Reader tra trạng thái ghi mốc của các quyết định xử lý lỗi đồng bộ theo record_id (id dòng nhật ký
// quyết định, QT-I9), kết quả đánh theo record_id chữ thường. Khoá chưa từng được blockchain-service
// nhận không có mặt trong kết quả.
type Reader interface {
	SyncErrorResolutions(ctx context.Context, recordIDs []string) (map[string]*Ref, error)
}

// GRPCReader gọi AnchorService của blockchain-service.
type GRPCReader struct {
	client bcv1.AnchorServiceClient
}

// NewGRPCReader dựng GRPCReader trên kết nối có sẵn.
func NewGRPCReader(conn grpc.ClientConnInterface) *GRPCReader {
	return &GRPCReader{client: bcv1.NewAnchorServiceClient(conn)}
}

// SyncErrorResolutions gọi BatchGetRecordAnchorStatus theo lô tối đa MaxBatch khoá.
func (g *GRPCReader) SyncErrorResolutions(ctx context.Context, ids []string) (map[string]*Ref, error) {
	out := make(map[string]*Ref, len(ids))
	for start := 0; start < len(ids); start += MaxBatch {
		end := min(start+MaxBatch, len(ids))
		req := &bcv1.BatchGetRecordAnchorStatusRequest{}
		for _, id := range ids[start:end] {
			req.Records = append(req.Records, &bcv1.LedgerRecordKey{
				RecordType: bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SYNC_ERROR_RESOLUTION, RecordId: id})
		}
		resp, err := g.client.BatchGetRecordAnchorStatus(ctx, req)
		if err != nil {
			return nil, fmt.Errorf("gọi AnchorService.BatchGetRecordAnchorStatus: %w", err)
		}
		for _, s := range resp.GetStatuses() {
			key := s.GetRecord()
			if key.GetRecordType() != bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SYNC_ERROR_RESOLUTION {
				continue
			}
			if ref, ok := FromStatus(s); ok {
				out[strings.ToLower(key.GetRecordId())] = ref
			}
		}
	}
	return out, nil
}

// FromStatus chuyển RecordAnchorStatus thành Ref. Lô chọn là lô có anchor_role = primary (ưu tiên
// lô cùng trạng thái với primary_status). Trạng thái hay enum UNSPECIFIED (hợp đồng không cho
// phép) thì bỏ, không đoán: trả false.
func FromStatus(s *bcv1.RecordAnchorStatus) (*Ref, bool) {
	status, ok := enumValue(s.GetPrimaryStatus().String(), "ANCHOR_STATUS_")
	if !ok {
		return nil, false
	}
	var chosen *bcv1.LedgerAnchor
	for _, a := range s.GetAnchors() {
		if a.GetAnchorRole() != bcv1.AnchorRole_ANCHOR_ROLE_PRIMARY {
			continue
		}
		if chosen == nil || (a.GetStatus() == s.GetPrimaryStatus() && chosen.GetStatus() != s.GetPrimaryStatus()) {
			chosen = a
		}
	}
	ref := &Ref{Status: status}
	if chosen == nil {
		return ref, true
	}
	d, ok := detail(chosen)
	if !ok {
		return nil, false
	}
	ref.Detail = d
	return ref, true
}

func detail(a *bcv1.LedgerAnchor) (*Detail, bool) {
	vals := map[string]string{}
	for _, x := range []struct{ name, raw, prefix string }{
		{"mode", a.GetAnchorMode().String(), "ANCHOR_MODE_"},
		{"network", a.GetNetwork().String(), "ANCHOR_NETWORK_"},
		{"role", a.GetAnchorRole().String(), "ANCHOR_ROLE_"},
		{"status", a.GetStatus().String(), "ANCHOR_STATUS_"},
		{"cross", a.GetCrossCheckStatus().String(), "ANCHOR_CROSS_CHECK_STATUS_"},
	} {
		v, ok := enumValue(x.raw, x.prefix)
		if !ok {
			return nil, false
		}
		vals[x.name] = v
	}
	d := &Detail{ID: a.GetAnchorId(), GroupID: a.GetAnchorGroupId(), Mode: vals["mode"], Network: vals["network"],
		Role: vals["role"], Status: vals["status"], CrossCheck: vals["cross"], MerkleRoot: a.GetMerkleRoot(),
		EventCount: a.GetEventCount(), ChainID: a.ChainId, TxHash: a.TxHash, BlockNumber: a.BlockNumber,
		RetryCount: a.GetRetryCount()}
	if t := a.GetSubmittedAt(); t != nil {
		v := t.AsTime()
		d.SubmittedAt = &v
	}
	if t := a.GetConfirmedAt(); t != nil {
		v := t.AsTime()
		d.ConfirmedAt = &v
	}
	return d, true
}

// enumValue đổi tên enum proto (ANCHOR_STATUS_CONFIRMED) thành giá trị Postgres (confirmed).
// UNSPECIFIED hay số lạ (proto trả chuỗi số) thì false.
func enumValue(raw, prefix string) (string, bool) {
	v, ok := strings.CutPrefix(raw, prefix)
	if !ok || v == "" || v == "UNSPECIFIED" {
		return "", false
	}
	return strings.ToLower(v), true
}
