//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"errors"
	"testing"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/partition"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

// withPayload sửa payload của sự kiện.
func withPayload(t *testing.T, env kafka.Envelope, edit func(map[string]any)) kafka.Envelope {
	t.Helper()
	var p map[string]any
	if err := json.Unmarshal(env.Payload, &p); err != nil {
		t.Fatal(err)
	}
	edit(p)
	b, err := json.Marshal(p)
	if err != nil {
		t.Fatal(err)
	}
	env.Payload = b
	return env
}

// Bản ghi ghi mốc nằm ở cột ledger_record_type, ledger_record_id (db/blockchain V003), không còn trong
// details; source_service lấy từ sự kiện, vắng thì "unknown"; dòng cũ (details.ledger_record) vẫn đọc được.
func TestLedgerColumnsSourceServiceAndLegacyRead(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	withSvc := withPayload(t, event("cot-1", "case_decision", "case_step_change", "batch"),
		func(p map[string]any) { p["source_service"] = "transaction-service" })
	if err := e.handler.Handle(ctx, withSvc); err != nil {
		t.Fatal(err)
	}
	if err := e.handler.Handle(ctx, event("cot-2", "auth", "", "batch")); err != nil {
		t.Fatal(err)
	}
	var rt, rid, src string
	var hasKey bool
	if err := adminPool.QueryRow(ctx, `SELECT ledger_record_type::text, ledger_record_id::text, source_service,
		details ? 'ledger_record' FROM blockchain.audit_log WHERE id = $1`, uuidFor("audit-cot-1")).Scan(&rt, &rid, &src, &hasKey); err != nil {
		t.Fatal(err)
	}
	if rt != "case_step_change" || rid != uuidFor("record-cot-1") || src != "transaction-service" || hasKey {
		t.Fatalf("cột mới: %s %s %s details.ledger_record=%v", rt, rid, src, hasKey)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE id = $1 AND ledger_record_id IS NULL
		AND source_service = 'unknown'`, uuidFor("audit-cot-2")); n != 1 {
		t.Fatal("sự kiện không có ledger_record, không source_service: hai cột rỗng, source_service unknown")
	}
	if c, err := e.st.CategoryForRecord(ctx, ledger.RecordCaseStepChange, uuidFor("record-cot-1")); err != nil || c == nil || *c != "case_decision" {
		t.Fatalf("đọc category theo cột: %v %v", c, err)
	}
	// Dòng ghi trước T2.3b: bản ghi ghi mốc trong details.ledger_record, hai cột rỗng.
	legacyRecord := uuidFor("record-cu")
	if _, err := adminPool.Exec(ctx, `INSERT INTO blockchain.audit_log (id, occurred_at, category, action_code, action_label,
		actor_kind, actor_label, source_service, details, anchor_mode, record_hash)
		VALUES ($1, '2026-12-12 08:00+07', 'data_edit', 'parcel.edit', 'Sửa dữ liệu', 'system', 'Hệ thống', 'unknown',
		jsonb_build_object('ledger_record', jsonb_build_object('record_type', 'legal_data_change', 'record_id', $2::text)),
		'batch', '\x00')`, uuidFor("audit-cu"), legacyRecord); err != nil {
		t.Fatal(err)
	}
	if c, err := e.st.CategoryForRecord(ctx, ledger.RecordLegalDataChange, legacyRecord); err != nil || c == nil || *c != "data_edit" {
		t.Fatalf("tương thích đọc dòng cũ: %v %v", c, err)
	}
	entries, _, err := e.st.ListAudit(ctx, store.AuditScope{All: true}, store.AuditFilter{Limit: 10})
	if err != nil {
		t.Fatal(err)
	}
	found := false
	for _, en := range entries {
		if en.ID == uuidFor("audit-cu") {
			found = en.LedgerRecordID != nil && *en.LedgerRecordID == legacyRecord
		}
	}
	if !found {
		t.Fatal("danh sách nhật ký phải đọc được ledger_record của dòng cũ")
	}
}

func verifyAnchorStamps(t *testing.T, e *env) (stamped, unstamped int) {
	t.Helper()
	rows, err := adminPool.Query(context.Background(), `SELECT merkle_root, tsa_token FROM blockchain.blockchain_anchor`)
	if err != nil {
		t.Fatal(err)
	}
	defer rows.Close()
	for rows.Next() {
		var root, tok []byte
		if err := rows.Scan(&root, &tok); err != nil {
			t.Fatal(err)
		}
		if tok == nil {
			unstamped++
			continue
		}
		if _, err := tsa.VerifyToken(tok, root, e.tsa.Trust); err != nil {
			t.Fatalf("token TSA mức lô không kiểm được trên merkle_root: %v", err)
		}
		stamped++
	}
	return stamped, unstamped
}

// Dấu thời gian RFC 3161 mức lô trên merkle_root: lô tức thời đóng dấu ngay lúc tạo, lô gom đóng dấu
// sau khi tạo; TSA ngừng thì lô vẫn tạo nhưng lô local_hash_chain chưa có dấu nằm pending (task T2.3f,
// G8, docs/05 mục 5.17), dấu thời gian đóng bổ sung khi TSA trở lại rồi mới xác nhận.
func TestBatchLevelTSA(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("lo-tuc-thoi", "case_decision", "case_approval", "immediate")); err != nil {
		t.Fatal(err)
	}
	if s, u := verifyAnchorStamps(t, e); s != 1 || u != 0 {
		t.Fatalf("lô tức thời có dấu mức lô ngay khi tạo: %d có, %d chưa", s, u)
	}
	ingestN(t, e, "lo-gom", 5)
	setScenario(t, "unavailable")
	if n, err := e.worker.BuildOnce(ctx); err != nil || n != 5 {
		t.Fatalf("gom lô khi TSA ngừng vẫn được: %d %v", n, err)
	}
	if _, err := e.worker.StampOnce(ctx); !errors.Is(err, tsa.ErrUnavailable) {
		t.Fatalf("TSA ngừng: StampOnce báo lỗi để thử lại, được %v", err)
	}
	if err := e.worker.SubmitOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE status = 'confirmed'`); n != 1 {
		t.Fatalf("chỉ lô đã có dấu mức lô được xác nhận: %d lô confirmed", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE status = 'pending' AND tsa_token IS NULL`); n != 1 {
		t.Fatalf("lô gom chưa có dấu nằm pending: %d", n)
	}
	if _, u := verifyAnchorStamps(t, e); u != 1 {
		t.Fatalf("lô gom chưa có dấu khi TSA ngừng: %d", u)
	}
	setScenario(t, "normal")
	if n, err := e.worker.StampOnce(ctx); err != nil || n != 1 {
		t.Fatalf("đóng dấu bổ sung: %d %v", n, err)
	}
	if s, u := verifyAnchorStamps(t, e); s != 2 || u != 0 {
		t.Fatalf("sau khi TSA trở lại mọi lô có dấu: %d %d", s, u)
	}
	if n, err := e.worker.StampOnce(ctx); err != nil || n != 0 {
		t.Fatalf("không đóng dấu lại lô đã có dấu: %d %v", n, err)
	}
	if err := e.worker.SubmitOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE status = 'confirmed'`); n != 2 {
		t.Fatalf("có dấu rồi thì lô gom được xác nhận: %d", n)
	}
	rep, err := e.verifier.RunOnce(ctx)
	if err != nil || rep.Anchors != 2 || rep.AnchorsUnstamped != 0 || len(rep.AnchorStampProblems) != 0 || rep.Break != nil {
		t.Fatalf("tác vụ kiểm toàn vẹn kiểm dấu mức lô: %+v %v", rep, err)
	}
}

// Phân vùng tháng: tài khoản svc_blockchain gọi được hàm bọc, gọi lại không tạo trùng; dòng ngoài mọi
// phân vùng tháng rơi vào DEFAULT (không mất nhật ký) và bị báo.
func TestAuditLogPartitions(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	m := &partition.Maintainer{Store: e.st, Logger: discard()}
	rep, err := m.RunOnce(ctx)
	if err != nil || !rep.CurrentMonth || rep.Ahead < partition.MonthsAhead || rep.DefaultRows != 0 || !rep.Healthy() {
		t.Fatalf("lượt đầu: %+v %v", rep, err)
	}
	if n, err := e.st.EnsureAuditLogPartitions(ctx, partition.MonthsAhead); err != nil || n != 0 {
		t.Fatalf("gọi lại không tạo trùng: %d %v", n, err)
	}
	far := event("xa", "auth", "", "batch")
	far.OccurredAt = time.Date(2031, 5, 1, 0, 0, 0, 0, time.UTC)
	if err := e.handler.Handle(ctx, far); err != nil {
		t.Fatalf("dòng ngoài phân vùng tháng vẫn ghi được (DEFAULT): %v", err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log_default`); n != 1 {
		t.Fatalf("dòng phải nằm ở DEFAULT: %d", n)
	}
	rep, err = m.RunOnce(ctx)
	if err != nil || rep.DefaultRows != 1 || rep.Healthy() {
		t.Fatalf("DEFAULT có dòng phải báo: %+v %v", rep, err)
	}
}

// Truy vấn của tuyến quản trị trên CSDL thật: phạm vi phường xã ở tầng truy vấn, dòng của mình,
// phân trang con trỏ, lô primary, tình trạng lớp.
func TestAdminQueries(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	unit := func(label, code string) kafka.Envelope {
		return withPayload(t, event(label, "case_decision", "case_step_change", "batch"),
			func(p map[string]any) { p["admin_unit_code"] = code })
	}
	for _, ev := range []kafka.Envelope{unit("pv-a1", "31117"), unit("pv-a2", "31117"), unit("pv-b1", "31120"),
		event("pv-null", "auth", "", "batch")} {
		if err := e.handler.Handle(ctx, ev); err != nil {
			t.Fatal(err)
		}
	}
	scoped := store.AuditScope{AdminUnits: []string{"31117"}}
	rows, _, err := e.st.ListAudit(ctx, scoped, store.AuditFilter{Limit: 50})
	if err != nil || len(rows) != 2 {
		t.Fatalf("cán bộ phường 31117 chỉ thấy 2 dòng của phường mình: %d %v", len(rows), err)
	}
	own := store.AuditScope{OwnOfficerID: uuidFor("officer-pv-b1")}
	if rows, _, _ := e.st.ListAudit(ctx, own, store.AuditFilter{Limit: 50}); len(rows) != 1 || rows[0].ID != uuidFor("audit-pv-b1") {
		t.Fatalf("audit.read_own chỉ thấy dòng của mình: %+v", rows)
	}
	if rows, _, _ := e.st.ListAudit(ctx, store.AuditScope{}, store.AuditFilter{Limit: 50}); len(rows) != 0 {
		t.Fatal("không phạm vi thì không thấy dòng nào")
	}
	if _, err := e.st.GetAudit(ctx, scoped, uuidFor("audit-pv-b1")); !errors.Is(err, store.ErrNotFound) {
		t.Fatalf("dòng phường khác: ErrNotFound, được %v", err)
	}
	page1, more, err := e.st.ListAudit(ctx, store.AuditScope{All: true}, store.AuditFilter{Limit: 3})
	if err != nil || len(page1) != 3 || !more {
		t.Fatalf("trang 1: %d %v %v", len(page1), more, err)
	}
	last := page1[2]
	page2, more, err := e.st.ListAudit(ctx, store.AuditScope{All: true},
		store.AuditFilter{Limit: 3, After: &store.AuditCursor{OccurredAt: last.OccurredAt, ID: last.ID}})
	if err != nil || len(page2) != 1 || more || page2[0].ID == last.ID {
		t.Fatalf("trang 2: %d %v %v", len(page2), more, err)
	}
	cat := "auth"
	if rows, _, _ := e.st.ListAudit(ctx, store.AuditScope{All: true}, store.AuditFilter{Limit: 50, Categories: []string{cat}}); len(rows) != 1 {
		t.Fatalf("lọc category: %d", len(rows))
	}
	c, err := e.st.CountAudit(ctx, scoped, time.Date(2026, 12, 12, 0, 0, 0, 0, time.UTC), time.Date(2026, 12, 13, 0, 0, 0, 0, time.UTC))
	if err != nil || c.Events != 2 {
		t.Fatalf("đếm theo phạm vi: %+v %v", c, err)
	}
	_, ub, err := e.st.LedgerStats(ctx)
	if err != nil || ub.Records != 3 {
		t.Fatalf("3 bản ghi chưa vào lô: %+v %v", ub, err)
	}
	if _, err := e.worker.BuildOnce(ctx); err != nil {
		t.Fatal(err)
	}
	stats, ub, err := e.st.LedgerStats(ctx)
	if err != nil || ub.Records != 0 || stats[ledger.NetworkLocalHashChain].PendingRecords != 3 {
		t.Fatalf("sau gom lô: %+v %+v %v", stats, ub, err)
	}
	keys := []store.RecordKey{{RecordType: ledger.RecordCaseStepChange, RecordID: uuidFor("record-pv-a1")}}
	anchors, err := e.st.AnchorsOfRecords(ctx, keys)
	if err != nil || len(anchors) != 1 || anchors[0].Role != ledger.RolePrimary || anchors[0].LeafIndex == nil ||
		anchors[0].HashChainSeq == nil || anchors[0].EventCount != 3 || anchors[0].TxHash != nil {
		t.Fatalf("lô của bản ghi: %+v %v", anchors, err)
	}
	list, total, err := e.st.ListAnchors(ctx, nil, 1, 20)
	if err != nil || total != 1 || len(list) != 1 {
		t.Fatalf("danh sách lô: %d %d %v", total, len(list), err)
	}
	besu := ledger.NetworkBesu
	if _, total, _ := e.st.ListAnchors(ctx, &besu, 1, 20); total != 0 {
		t.Fatal("lọc lớp besu: không có lô")
	}
}
