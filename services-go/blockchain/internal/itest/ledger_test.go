//go:build integration

package itest

import (
	"context"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"sync"
	"testing"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/merkle"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

// ingestN ghi n sự kiện ghi mốc theo lô, song song, để kiểm ghi tuần tự an toàn đồng thời.
func ingestN(t *testing.T, e *env, prefix string, n int) []string {
	t.Helper()
	labels := make([]string, n)
	var wg sync.WaitGroup
	errs := make(chan error, n)
	for i := range n {
		labels[i] = fmt.Sprintf("%s-%02d", prefix, i)
		ev := event(labels[i], "case_decision", "case_step_change", "batch")
		wg.Add(1)
		go func() {
			defer wg.Done()
			ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
			defer cancel()
			errs <- e.handler.Handle(ctx, ev)
		}()
	}
	wg.Wait()
	close(errs)
	for err := range errs {
		if err != nil {
			t.Fatal(err)
		}
	}
	return labels
}

func TestHashChainConcurrentAndTamperDetected(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ingestN(t, e, "chuoi", 12)
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log`); n != 12 {
		t.Fatalf("audit_log có %d dòng", n)
	}
	rep, err := e.verifier.RunOnce(context.Background())
	if err != nil || rep.Break != nil || rep.Links != 12 || rep.Unstamped != 0 || len(rep.StampProblems) != 0 {
		t.Fatalf("chuỗi nguyên vẹn, mọi mắt có dấu thời gian kiểm được: %+v %v", rep, err)
	}
	// Mắt chuỗi khớp thứ tự seq: không có hai mắt cùng trỏ một mắt trước, không có mắt nào lệch.
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain a
		JOIN blockchain.transaction_hash_chain b ON b.seq = (SELECT max(seq) FROM blockchain.transaction_hash_chain WHERE seq < a.seq)
		WHERE a.prev_chain_hash <> b.chain_hash`); n != 0 {
		t.Fatalf("%d mắt không nối vào mắt liền trước theo seq", n)
	}
	mid := int64(queryInt(t, `SELECT seq FROM blockchain.transaction_hash_chain ORDER BY seq OFFSET 5 LIMIT 1`))
	tamper(t, mid)
	rep, err = e.verifier.RunOnce(context.Background())
	if err != nil || rep.Break == nil || rep.Break.Seq != mid {
		t.Fatalf("sửa mắt %d giữa chuỗi phải bị phát hiện đúng chỗ: %+v %v", mid, rep, err)
	}
}

func TestMerkleProofsReverifiableFromDB(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	labels := ingestN(t, e, "merkle", 7)
	ctx := context.Background()
	if n, err := e.worker.BuildOnce(ctx); err != nil || n != 7 {
		t.Fatalf("gom lô: %d %v", n, err)
	}
	if err := e.worker.SubmitOnce(ctx); err != nil {
		t.Fatal(err)
	}
	var root []byte
	var status string
	var count int
	var anchorID string
	if err := adminPool.QueryRow(ctx, `SELECT id::text, merkle_root, status::text, event_count FROM blockchain.blockchain_anchor`).
		Scan(&anchorID, &root, &status, &count); err != nil {
		t.Fatal(err)
	}
	if status != "confirmed" || count != 7 {
		t.Fatalf("lô lớp 1 phải confirmed, 7 bản ghi: %s %d", status, count)
	}
	rows, err := adminPool.Query(ctx, `SELECT record_hash, leaf_index, merkle_proof FROM blockchain.anchor_record_link WHERE anchor_id = $1`, anchorID)
	if err != nil {
		t.Fatal(err)
	}
	defer rows.Close()
	seen := map[string]bool{}
	for rows.Next() {
		var rh []byte
		var idx int
		var raw []byte
		if err := rows.Scan(&rh, &idx, &raw); err != nil {
			t.Fatal(err)
		}
		var hexes []string
		if err := json.Unmarshal(raw, &hexes); err != nil {
			t.Fatal(err)
		}
		proof := make([][]byte, len(hexes))
		for i, h := range hexes {
			proof[i], _ = hex.DecodeString(h)
		}
		if !merkle.Verify(rh, idx, count, proof, root) {
			t.Fatalf("bằng chứng lá %d không kiểm lại được", idx)
		}
		bad := append([]byte(nil), rh...)
		bad[0] ^= 1
		if merkle.Verify(bad, idx, count, proof, root) {
			t.Fatal("lá bị sửa không được qua bằng chứng")
		}
		seen[hex.EncodeToString(rh)] = true
	}
	for _, l := range labels {
		if !seen[hex.EncodeToString(recordHashOf(l))] {
			t.Fatalf("thiếu lá của %s", l)
		}
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.outbox_event WHERE event_name = 'audit.anchor_confirmed'`); n != 1 {
		t.Fatalf("phải phát audit.anchor_confirmed một lần, được %d", n)
	}
}

func TestImmediateDecisionAnchoredAtInsert(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	// Phát batch nhưng case_rejection luôn tức thời.
	if err := e.handler.Handle(ctx, event("tuchoi", "case_decision", "case_rejection", "batch")); err != nil {
		t.Fatal(err)
	}
	var mode string
	var hasAnchor bool
	if err := adminPool.QueryRow(ctx, `SELECT anchor_mode::text, anchor_id IS NOT NULL FROM blockchain.audit_log`).Scan(&mode, &hasAnchor); err != nil {
		t.Fatal(err)
	}
	if mode != "immediate" || !hasAnchor {
		t.Fatalf("từ chối hồ sơ ghi mốc tức thời: %s %v", mode, hasAnchor)
	}
	if err := e.worker.SubmitOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE anchor_mode = 'immediate' AND status = 'confirmed'`); n != 1 {
		t.Fatal("lô tức thời phải được xác nhận trên lớp 1")
	}
	// Gửi lại cùng sự kiện: khử trùng, không thêm dòng.
	if err := e.handler.Handle(ctx, event("tuchoi", "case_decision", "case_rejection", "batch")); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain`); n != 1 {
		t.Fatal("sự kiện lặp không nối thêm mắt chuỗi")
	}
}

func TestTSATokenStoredAndOutageRetried(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("tsa-1", "case_decision", "case_step_change", "batch")); err != nil {
		t.Fatal(err)
	}
	var token []byte
	var authority string
	if err := adminPool.QueryRow(ctx, `SELECT tsa_token, tsa_authority FROM blockchain.transaction_hash_chain`).Scan(&token, &authority); err != nil {
		t.Fatal(err)
	}
	trust, _ := tsa.LoadTrustPool(trustFile)
	if _, err := tsa.VerifyToken(token, recordHashOf("tsa-1"), trust); err != nil || authority == "" {
		t.Fatalf("token RFC 3161 đã lưu phải kiểm lại được: %v", err)
	}

	setScenario(t, "unavailable")
	done := make(chan error, 1)
	go func() {
		cctx, cancel := context.WithTimeout(ctx, 30*time.Second)
		defer cancel()
		done <- e.handler.Handle(cctx, event("tsa-2", "case_decision", "case_step_change", "batch"))
	}()
	time.Sleep(500 * time.Millisecond)
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain`); n != 1 {
		t.Fatal("TSA không khả dụng: chưa nối chuỗi, sự kiện chờ thử lại")
	}
	setScenario(t, "normal")
	if err := <-done; err != nil {
		t.Fatalf("TSA trở lại thì sự kiện phải ghi được: %v", err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain WHERE tsa_token IS NOT NULL`); n != 2 {
		t.Fatal("mắt thứ hai phải có dấu thời gian")
	}
}

// testCode đúng định dạng nhận nhưng không phải mã do sàn sinh (không có trong bảng).
const testCode = "MaXacMinhGiaLap_0123456789"

// codeOf đọc mã xác minh đã gán của bản ghi (tài khoản postgres); rỗng khi chưa có.
func codeOf(t *testing.T, rt ledger.RecordType, id string) string {
	t.Helper()
	var code string
	err := adminPool.QueryRow(context.Background(), `SELECT COALESCE(max(code), '') FROM blockchain.verification_code
		WHERE record_type = $1::text::blockchain.ledger_record_type AND record_id = $2::uuid`, string(rt), id).Scan(&code)
	if err != nil {
		t.Fatal(err)
	}
	return code
}

func lookup(t *testing.T, e *env, res verify.Resolver, code string) map[string]any {
	t.Helper()
	h := &verify.Handler{Service: &verify.Service{Resolver: res, Store: e.st, Registry: e.registry},
		Scanner: &verify.Scanner{Step: time.Millisecond, Max: time.Millisecond}, Alerts: e.st,
		IPPepper: []byte(pepper), Logger: discard()}
	mux := http.NewServeMux()
	mux.Handle(verify.Path, h)
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/api/v1/verification-codes/"+code, nil))
	if rec.Code != 200 {
		t.Fatalf("status %d", rec.Code)
	}
	var body struct {
		Data map[string]any `json:"data"`
	}
	if err := json.Unmarshal(rec.Body.Bytes(), &body); err != nil || len(body.Data) != 4 {
		t.Fatalf("phải đúng bốn trường: %s", rec.Body.String())
	}
	return body.Data
}

func TestVerificationCodeLookup(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("tracuu", "case_decision", "case_approval", "immediate")); err != nil {
		t.Fatal(err)
	}
	res := verify.TableResolver{Codes: e.st}
	if c := codeOf(t, ledger.RecordCaseApproval, uuidFor("record-tracuu")); c != "" {
		t.Fatalf("chưa ghi mốc xong thì không có mã: %q", c)
	}
	if err := e.worker.SubmitOnce(ctx); err != nil {
		t.Fatal(err)
	}
	code := codeOf(t, ledger.RecordCaseApproval, uuidFor("record-tracuu"))
	if len(code) != 22 {
		t.Fatalf("đã ghi mốc: đúng một mã 22 ký tự, được %q", code)
	}
	d := lookup(t, e, res, code)
	if d["is_valid"] != true || d["integrity_status"] != "confirmed" || d["anchored_at"] == nil || d["event_category"] != "case_decision" {
		t.Fatalf("đã ghi mốc: confirmed kèm thời điểm: %v", d)
	}
	tamper(t, int64(queryInt(t, `SELECT seq FROM blockchain.transaction_hash_chain`)))
	d = lookup(t, e, res, code)
	if d["is_valid"] != true || d["integrity_status"] != "failed" {
		t.Fatalf("mắt chuỗi bị sửa: failed, được %v", d)
	}
	for _, wrong := range []string{testCode, code[:21] + "A" + "x", "AAAAAAAAAAAAAAAAAAAAAA"} {
		d = lookup(t, e, res, wrong)
		if d["is_valid"] != false || d["anchored_at"] != nil || d["event_category"] != nil || d["integrity_status"] != nil {
			t.Fatalf("mã không có trong bảng: không hợp lệ, ba trường null: %s %v", wrong, d)
		}
	}
}

func TestPrimaryBesuNeverProducesFakeCode(t *testing.T) {
	e := newEnv(t, ledger.NetworkBesu, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("besu", "case_decision", "case_approval", "immediate")); err != nil {
		t.Fatal(err)
	}
	for range 3 {
		if err := e.worker.SubmitOnce(ctx); err != nil {
			t.Fatal(err)
		}
	}
	var status string
	var tx, block, chainID any
	var retries int
	if err := adminPool.QueryRow(ctx, `SELECT status::text, tx_hash, block_number, chain_id, retry_count
		FROM blockchain.blockchain_anchor WHERE network = 'besu' AND anchor_role = 'primary'`).Scan(&status, &tx, &block, &chainID, &retries); err != nil {
		t.Fatal(err)
	}
	if status != "pending" || tx != nil || block != nil || chainID != nil || retries == 0 {
		t.Fatalf("Besu chưa hiện thực: lô nằm chờ pending, không tx_hash, số khối, chain id: %s %v %v %v %d", status, tx, block, chainID, retries)
	}
	// Lớp 1 vẫn ghi ở vai archive.
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE network = 'local_hash_chain' AND anchor_role = 'archive' AND status = 'confirmed'`); n != 1 {
		t.Fatal("lớp 1 phải ghi archive và xác nhận")
	}
	sts, err := e.st.RecordStatuses(ctx, []store.RecordKey{{RecordType: ledger.RecordCaseApproval, RecordID: uuidFor("record-besu")}})
	if err != nil || len(sts) != 1 || sts[0].PrimaryStatus != ledger.StatusPending || sts[0].AnchoredAt != nil {
		t.Fatalf("trạng thái primary pending, không thời điểm ghi mốc: %+v %v", sts, err)
	}
	// Lớp 1 ở vai archive đã confirmed nhưng primary (Besu) chưa: không có mã xác minh nào (QT-VC9).
	if _, err := e.worker.AssignCodesOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != 0 || sts[0].VerificationCode != nil {
		t.Fatalf("primary chưa xác nhận: không có mã, được %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.outbox_event WHERE event_name = 'audit.anchor_failed'`); n != 0 {
		t.Fatal("lớp chưa khả dụng không phải thất bại")
	}
}
