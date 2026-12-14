//go:build integration

package itest

import (
	"context"
	"regexp"
	"sync"
	"testing"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/anchoring"
	"gddd-cantho/services-go/blockchain/internal/grpcapi"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

// chk_vc_code_format của db/blockchain V005.
var vcFormat = regexp.MustCompile(`^[A-Za-z0-9_-]{21}[AQgw]$`)

func primaryAnchorID(t *testing.T) string {
	t.Helper()
	var id string
	if err := adminPool.QueryRow(context.Background(), `SELECT id::text FROM blockchain.blockchain_anchor
		WHERE anchor_role = 'primary' ORDER BY created_at DESC LIMIT 1`).Scan(&id); err != nil {
		t.Fatal(err)
	}
	return id
}

// Lô batch: chưa xác nhận thì không có mã; sau xác nhận mỗi bản ghi đúng một mã, các mã khác nhau,
// đúng định dạng; gRPC BatchGetRecordAnchorStatus trả đúng mã đã lưu.
func TestVerificationCodesAssignedOnConfirmBatch(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	labels := ingestN(t, e, "malo", 6)
	if _, err := e.worker.BuildOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if n, err := e.st.AssignVerificationCodes(ctx, primaryAnchorID(t)); err != nil || n != 0 {
		t.Fatalf("lô pending: không gán mã nào: %d %v", n, err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != 0 {
		t.Fatal("chưa xác nhận: không có mã")
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != len(labels) {
		t.Fatalf("sau xác nhận: %d mã, muốn %d", n, len(labels))
	}
	if n := queryInt(t, `SELECT count(DISTINCT code) FROM blockchain.verification_code`); n != len(labels) {
		t.Fatal("mỗi bản ghi một mã riêng")
	}
	srv := &grpcapi.Server{Store: e.st, Verify: &verify.Service{Resolver: verify.TableResolver{Codes: e.st}, Store: e.st,
		Registry: e.registry}, Layers: e.layers, Logger: discard()}
	var keys []*bcv1.LedgerRecordKey
	for _, l := range labels {
		keys = append(keys, &bcv1.LedgerRecordKey{RecordType: bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_STEP_CHANGE,
			RecordId: uuidFor("record-" + l)})
	}
	resp, err := srv.BatchGetRecordAnchorStatus(ctx, &bcv1.BatchGetRecordAnchorStatusRequest{Records: keys})
	if err != nil || len(resp.GetStatuses()) != len(labels) {
		t.Fatalf("BatchGetRecordAnchorStatus: %v", err)
	}
	for _, st := range resp.GetStatuses() {
		want := codeOf(t, ledger.RecordCaseStepChange, st.GetRecord().GetRecordId())
		if st.GetPrimaryStatus() != bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED || st.GetVerificationCode() != want ||
			!vcFormat.MatchString(want) {
			t.Fatalf("mã trả qua gRPC phải là mã đã lưu: %q, %q", st.GetVerificationCode(), want)
		}
		v, err := srv.VerifyVerificationCode(ctx, &bcv1.VerifyVerificationCodeRequest{VerificationCode: want})
		if err != nil || !v.GetIsValid() || v.GetIntegrityStatus() != bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED || v.AnchoredAt == nil {
			t.Fatalf("tra mã qua gRPC: %+v %v", v, err)
		}
	}
	v, err := srv.VerifyVerificationCode(ctx, &bcv1.VerifyVerificationCodeRequest{VerificationCode: testCode})
	if err != nil || v.GetIsValid() || v.AnchoredAt != nil || v.GetIntegrityStatus() != 0 || v.GetEventCategory() != 0 {
		t.Fatalf("mã không tồn tại: is_valid false, không lộ gì: %+v %v", v, err)
	}
}

// restriction_add đi tức thời (G1): lô một bản ghi, xác nhận xong có mã.
func TestRestrictionAddImmediateGetsCode(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("ngan-chan", "data_edit", "restriction_add", "batch")); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE anchor_mode = 'immediate' AND event_count = 1`); n != 1 {
		t.Fatal("restriction_add phải được nâng lên ghi mốc tức thời")
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	if c := codeOf(t, ledger.RecordRestrictionAdd, uuidFor("record-ngan-chan")); !vcFormat.MatchString(c) {
		t.Fatalf("restriction_add đã xác nhận phải có mã: %q", c)
	}
}

// Tác vụ bù chạy đồng thời từ nhiều bản sao không tạo hai mã cho một bản ghi.
func TestVerificationCodeBackfillConcurrent(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	labels := ingestN(t, e, "dongthoi", 20)
	if _, err := e.worker.BuildOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	// Giả lập lô đã xác nhận trước khi có bảng mã: chủ CSDL dọn bảng (service không có quyền này).
	if _, err := adminPool.Exec(ctx, `TRUNCATE blockchain.verification_code`); err != nil {
		t.Fatal(err)
	}
	ids, err := e.st.AnchorsMissingCodes(ctx, 10)
	if err != nil || len(ids) != 1 {
		t.Fatalf("một lô primary thiếu mã: %v %v", ids, err)
	}
	const workers = 8
	var wg sync.WaitGroup
	totals := make(chan int, workers)
	errs := make(chan error, workers)
	for i := range workers {
		st, err := store.Open(ctx, svcURL, "")
		if err != nil {
			t.Fatal(err)
		}
		t.Cleanup(st.Close)
		wg.Add(1)
		go func() {
			defer wg.Done()
			var n int
			var err error
			if i%2 == 0 {
				n, err = st.AssignVerificationCodes(ctx, ids[0])
			} else {
				w := &anchoring.Worker{Store: st, Registry: e.worker.Registry, Layers: e.worker.Layers, Logger: discard()}
				n, err = w.AssignCodesOnce(ctx)
			}
			totals <- n
			errs <- err
		}()
	}
	wg.Wait()
	close(totals)
	close(errs)
	for err := range errs {
		if err != nil {
			t.Fatal(err)
		}
	}
	sum := 0
	for n := range totals {
		sum += n
	}
	if sum != len(labels) {
		t.Fatalf("tổng số mã gán bởi các bản sao: %d, muốn %d", sum, len(labels))
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != len(labels) {
		t.Fatalf("mỗi bản ghi đúng một mã: %d", n)
	}
	if ids, _ := e.st.AnchorsMissingCodes(ctx, 10); len(ids) != 0 {
		t.Fatal("không còn lô thiếu mã")
	}
	// Chạy lại không gán thêm (idempotent).
	if n, err := e.worker.AssignCodesOnce(ctx); err != nil || n != 0 {
		t.Fatalf("chạy lại: %d %v", n, err)
	}
}

// Mã trùng (uq_vc_code) thì sinh lại, không dùng mã khác dạng (QT-VC9).
func TestVerificationCodeCollisionRegenerates(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("trung-1", "case_decision", "case_approval", "immediate")); err != nil {
		t.Fatal(err)
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	taken := codeOf(t, ledger.RecordCaseApproval, uuidFor("record-trung-1"))
	calls := 0
	e.st.SetCodeGenerator(func() (string, error) {
		calls++
		if calls <= 2 {
			return taken, nil // hai lần đầu ra đúng mã đã có
		}
		return store.NewVerificationCode()
	})
	if err := e.handler.Handle(ctx, event("trung-2", "case_decision", "case_approval", "immediate")); err != nil {
		t.Fatal(err)
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	got := codeOf(t, ledger.RecordCaseApproval, uuidFor("record-trung-2"))
	if got == "" || got == taken || !vcFormat.MatchString(got) || calls != 3 {
		t.Fatalf("trùng mã phải sinh lại: %q (đã có %q), %d lần sinh", got, taken, calls)
	}
	// Bộ sinh hỏng (luôn trùng): không gán mã giả, lô không được ghi nhận xác nhận, thử lại lượt sau.
	e.st.SetCodeGenerator(func() (string, error) { return taken, nil })
	if err := e.handler.Handle(ctx, event("trung-3", "case_decision", "case_approval", "immediate")); err != nil {
		t.Fatal(err)
	}
	if err := stampSubmit(ctx, e); err == nil {
		t.Fatal("bộ sinh luôn trùng phải báo lỗi")
	}
	if c := codeOf(t, ledger.RecordCaseApproval, uuidFor("record-trung-3")); c != "" {
		t.Fatalf("không được có mã: %q", c)
	}
	e.st.SetCodeGenerator(nil)
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	if c := codeOf(t, ledger.RecordCaseApproval, uuidFor("record-trung-3")); !vcFormat.MatchString(c) {
		t.Fatalf("lượt sau phải có mã: %q", c)
	}
}
