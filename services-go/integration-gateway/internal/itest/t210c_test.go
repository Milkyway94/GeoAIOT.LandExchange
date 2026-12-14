//go:build integration

package itest

import (
	"context"
	"sync"
	"testing"
	"time"

	"google.golang.org/protobuf/proto"
	"google.golang.org/protobuf/types/known/timestamppb"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
)

// fakeLedger là AnchorService giả trong tiến trình (blockchain-service): chỉ trả khoá đã được đặt.
type fakeLedger struct {
	bcv1.UnimplementedAnchorServiceServer
	mu       sync.Mutex
	statuses map[string]*bcv1.RecordAnchorStatus
	keys     []*bcv1.LedgerRecordKey
}

func (f *fakeLedger) BatchGetRecordAnchorStatus(_ context.Context,
	r *bcv1.BatchGetRecordAnchorStatusRequest) (*bcv1.BatchGetRecordAnchorStatusResponse, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	out := &bcv1.BatchGetRecordAnchorStatusResponse{}
	for _, k := range r.GetRecords() {
		f.keys = append(f.keys, k)
		if s, ok := f.statuses[k.GetRecordId()]; ok && k.GetRecordType() == bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SYNC_ERROR_RESOLUTION {
			out.Statuses = append(out.Statuses, s)
		}
	}
	return out, nil
}

func (f *fakeLedger) set(id string, s *bcv1.RecordAnchorStatus) {
	f.mu.Lock()
	defer f.mu.Unlock()
	f.statuses[id] = s
}

// T2.10c: hành động theo mã lỗi (QT-I7), no_action → ignored (QT-I8), SyncError.anchor đọc qua
// AnchorService, id sai dạng 400. Chạy trên PostgreSQL thật bằng svc_integration_gateway.
func TestAdminT210c(t *testing.T) {
	a := newAdminEnv(t)
	ids := seedErrors(t)
	tokA := a.token(t, officerA, time.Minute, a.key)
	tokB := a.token(t, officerB, time.Minute, a.key)
	note := func(action string) string {
		return `{"resolution_action":"` + action + `","resolution_note":"Ghi chú xử lý giả lập đủ dài."}`
	}

	// QT-I7: sai tổ hợp trả 400, bản ghi và hộp thư ra không đổi.
	for _, tc := range []struct{ tok, id, action string }{
		{tokA, ids["A"], "no_action"}, {tokA, ids["A"], "manual_assign"}, {tokB, ids["B"], "no_action"},
		{tokA, ids["C"], "confirm_external"}, {tokA, ids["C"], "no_action"},
	} {
		st, body, _ := a.call(t, "POST", "/api/v1/admin/sync-errors/"+tc.id+"/resolve", tc.tok, note(tc.action), nil)
		if st != 400 || errorCode(body) != "VALIDATION_FAILED" {
			t.Fatalf("%s %s: %d %v", tc.id, tc.action, st, body)
		}
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.sync_error_queue WHERE status <> 'open'`); n != 0 {
		t.Fatalf("sai tổ hợp không được ghi: %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE payload->>'action_code' = 'sync_error.resolve'`); n != 0 {
		t.Fatalf("sai tổ hợp không được ghi nhật ký: %d", n)
	}

	// id sai dạng: 400 ở chi tiết và resolve.
	for _, p := range []string{"/api/v1/admin/sync-errors/khong-phai-uuid", "/api/v1/admin/sync-errors/123"} {
		if st, body, _ := a.call(t, "GET", p, tokA, "", nil); st != 400 || errorCode(body) != "VALIDATION_FAILED" {
			t.Fatalf("GET %s: %d %v", p, st, body)
		}
		if st, body, _ := a.call(t, "POST", p+"/resolve", tokA, note("confirm_platform"), nil); st != 400 || errorCode(body) != "VALIDATION_FAILED" {
			t.Fatalf("POST %s: %d %v", p, st, body)
		}
	}

	// Chưa có quyết định: anchor null, không gọi blockchain-service.
	st, body, _ := a.call(t, "GET", "/api/v1/admin/sync-errors/"+ids["A"], tokA, "", nil)
	if d := body["data"].(map[string]any); st != 200 || d["anchor"] != nil || len(a.ledger.keys) != 0 {
		t.Fatalf("chưa quyết định: %d %v", st, d["anchor"])
	}

	// Quyết định A: phản hồi anchor pending (sự kiện ghi mốc còn trong hộp thư ra).
	st, body, _ = a.call(t, "POST", "/api/v1/admin/sync-errors/"+ids["A"]+"/resolve", tokA, note("confirm_platform"), nil)
	d := body["data"].(map[string]any)
	if an, _ := d["anchor"].(map[string]any); st != 200 || an["status"] != "pending" || an["tx_hash"] != nil {
		t.Fatalf("resolve: %d %v", st, d)
	}
	// QT-I9: khoá ghi mốc = resolution_audit_log_id = aggregate_id của audit.entry_recorded, khác id bản ghi lỗi.
	keyA, _ := d["resolution_audit_log_id"].(string)
	if keyA == "" || keyA == ids["A"] || joined(queryStrings(t, `SELECT resolution_audit_log_id::text FROM land_parcel.sync_error_queue
		WHERE id = $1::uuid`, ids["A"])) != keyA {
		t.Fatalf("resolution_audit_log_id: %v", d)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event WHERE event_name = 'audit.entry_recorded'
		AND aggregate_id = $1 AND payload->'ledger_record'->>'record_type' = 'sync_error_resolution'
		AND payload->'ledger_record'->>'record_id' = $1 AND payload->'ledger_record'->>'source_table' = 'sync_error_queue'`, keyA); n != 1 {
		t.Fatalf("quyết định phải kèm ledger_record theo khoá mới: %d", n)
	}
	// blockchain-service chưa nhận khoá: vẫn pending.
	_, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors/"+ids["A"], tokA, "", nil)
	if an, _ := body["data"].(map[string]any)["anchor"].(map[string]any); an["status"] != "pending" {
		t.Fatalf("chưa nhận: %v", body)
	}
	a.ledger.mu.Lock()
	k := a.ledger.keys[len(a.ledger.keys)-1]
	a.ledger.mu.Unlock()
	if k.GetRecordType() != bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SYNC_ERROR_RESOLUTION || k.GetRecordId() != keyA {
		t.Fatalf("khoá tra: %v", k)
	}

	// Lô primary đã xác nhận trên Besu (giá trị giả lập của AnchorService giả): trả đúng giá trị.
	a.ledger.set(keyA, &bcv1.RecordAnchorStatus{Record: k, PrimaryStatus: bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED,
		Anchors: []*bcv1.LedgerAnchor{{AnchorId: "0193b8a4-7c1e-7d2a-9f3b-0000000000c1", AnchorGroupId: "0193b8a4-7c1e-7d2a-9f3b-0000000000c2",
			AnchorMode: bcv1.AnchorMode_ANCHOR_MODE_BATCH, Network: bcv1.AnchorNetwork_ANCHOR_NETWORK_BESU,
			AnchorRole: bcv1.AnchorRole_ANCHOR_ROLE_PRIMARY, Status: bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED,
			CrossCheckStatus: bcv1.AnchorCrossCheckStatus_ANCHOR_CROSS_CHECK_STATUS_NOT_APPLICABLE, MerkleRoot: []byte{0xde, 0xad},
			EventCount: 4, ChainId: proto.String("20261"), TxHash: proto.String("0xgialap"), BlockNumber: proto.Int64(7),
			ConfirmedAt: timestamppb.New(time.Date(2026, 12, 13, 1, 0, 0, 0, time.UTC))}}})
	_, body, _ = a.call(t, "GET", "/api/v1/admin/sync-errors?status=resolved", tokA, "", nil)
	items := body["data"].([]any)
	if len(items) != 1 {
		t.Fatalf("lọc resolved: %v", body)
	}
	an, _ := items[0].(map[string]any)["anchor"].(map[string]any)
	if an["status"] != "confirmed" || an["network"] != "besu" || an["anchor_role"] != "primary" || an["tx_hash"] != "0xgialap" ||
		an["merkle_root"] != "dead" || an["confirmed_at"] != "2026-12-13T08:00:00+07:00" {
		t.Fatalf("anchor: %v", an)
	}

	// QT-I8: no_action cho e_other chuyển ignored, vẫn ghi nhật ký kèm ghi mốc.
	var otherID string
	if err := adminPool.QueryRow(context.Background(), `INSERT INTO land_parcel.sync_error_queue
		(endpoint_code, error_code, error_message, admin_unit_code) VALUES ('ilis', 'e_other', 'Lỗi giả lập', $1)
		RETURNING id::text`, wardA).Scan(&otherID); err != nil {
		t.Fatal(err)
	}
	st, body, _ = a.call(t, "POST", "/api/v1/admin/sync-errors/"+otherID+"/resolve", tokA, note("no_action"), nil)
	if d := body["data"].(map[string]any); st != 200 || d["status"] != "ignored" || d["resolved_at"] == nil {
		t.Fatalf("no_action: %d %v", st, body)
	}
	if got := queryStrings(t, `SELECT status::text || ' ' || (resolved_at IS NOT NULL)::text FROM land_parcel.sync_error_queue
		WHERE id = $1::uuid`, otherID); joined(got) != "ignored true" {
		t.Fatalf("no_action trên CSDL: %v", got)
	}
	if n := queryInt(t, `SELECT count(*) FROM land_parcel.integration_outbox_event e JOIN land_parcel.sync_error_queue q
		ON q.resolution_audit_log_id::text = e.aggregate_id AND q.id = $1::uuid
		WHERE e.event_name = 'audit.entry_recorded' AND e.payload->'ledger_record'->>'record_id' = e.aggregate_id`, otherID); n != 1 {
		t.Fatalf("no_action vẫn ghi mốc: %d", n)
	}
}
