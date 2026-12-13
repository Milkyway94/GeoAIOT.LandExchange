//go:build integration

package itest

import (
	"context"
	"errors"
	"testing"
	"time"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/grpcapi"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
	"gddd-cantho/services-go/blockchain/internal/verify"

	"google.golang.org/protobuf/types/known/timestamppb"
)

// tsaDownWithin là thời hạn một sự kiện phải ghi xong khi TSA ngừng: đủ cho CSDL, nhỏ hơn hẳn giãn cách
// thử lại; nếu handler chờ TSA thì vượt.
const tsaDownWithin = 5 * time.Second

func handleQuick(t *testing.T, e *env, label, recordType, mode string) {
	t.Helper()
	ctx, cancel := context.WithTimeout(context.Background(), tsaDownWithin)
	defer cancel()
	if err := e.handler.Handle(ctx, event(label, "case_decision", recordType, mode)); err != nil {
		t.Fatalf("sự kiện %s phải ghi ngay khi TSA ngừng: %v", label, err)
	}
}

func statusOf(t *testing.T, e *env, rt ledger.RecordType, label string) store.RecordStatus {
	t.Helper()
	sts, err := e.st.RecordStatuses(context.Background(), []store.RecordKey{{RecordType: rt, RecordID: uuidFor("record-" + label)}})
	if err != nil || len(sts) != 1 {
		t.Fatalf("đọc trạng thái %s: %v", label, err)
	}
	return sts[0]
}

// G8 (task T2.3f; docs/05 mục 5.17 dòng "TSA không phản hồi — mắt chuỗi băm nội bộ", docs/04 mục
// 3.13a, docs/09 mục 9.6 lớp 1, CC-193): TSA ngừng thì audit_log và mắt chuỗi ghi ngay, mắt chuỗi không
// token; lô local_hash_chain nằm pending, không mã xác minh, không mã giả; TSA trở lại thì lô có dấu mức
// lô trên merkle_root, confirmed, có mã; mắt chuỗi đã ghi không được đóng dấu bổ sung; không mất sự kiện.
func TestTSAOutageWritesChainImmediatelyAndConfirmsAfterBatchStamp(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()

	// TSA chạy: mắt chuỗi có dấu riêng kiểm lại được.
	handleQuick(t, e, "g8-truoc", "case_step_change", "batch")
	var token []byte
	var authority string
	if err := adminPool.QueryRow(ctx, `SELECT tsa_token, tsa_authority FROM blockchain.transaction_hash_chain`).Scan(&token, &authority); err != nil {
		t.Fatal(err)
	}
	if _, err := tsa.VerifyToken(token, recordHashOf("g8-truoc"), e.tsa.Trust); err != nil || authority == "" {
		t.Fatalf("token RFC 3161 đã lưu phải kiểm lại được: %v", err)
	}

	setScenario(t, "unavailable")
	handleQuick(t, e, "g8-gom-1", "case_step_change", "batch")
	handleQuick(t, e, "g8-gom-2", "case_step_change", "batch")
	handleQuick(t, e, "g8-duyet", "case_approval", "immediate")
	srv := &grpcapi.Server{Store: e.st, TSA: &tsa.LinkStamper{TSA: e.tsa, Cooldown: time.Minute},
		Verify: &verify.Service{Resolver: verify.TableResolver{Codes: e.st}, Store: e.st, Registry: e.registry},
		Layers: e.layers, Immediate: map[ledger.RecordType]bool{ledger.RecordCaseRejection: true}, Pepper: []byte(pepper), Logger: discard()}
	grpcHash := recordHashOf("g8-grpc")
	resp, err := srv.SubmitAnchorRecord(ctx, &bcv1.SubmitAnchorRecordRequest{
		Record:      &bcv1.LedgerRecordKey{RecordType: bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_CASE_REJECTION, RecordId: uuidFor("record-g8-grpc")},
		SourceTable: "transaction.case_state_history", RecordHash: grpcHash, CanonicalizationVersion: 1,
		AnchorMode: bcv1.AnchorMode_ANCHOR_MODE_IMMEDIATE, OccurredAt: timestamppb.Now()})
	if err != nil {
		t.Fatalf("gRPC SubmitAnchorRecord khi TSA ngừng phải nhận ngay: %v", err)
	}
	if st := resp.GetStatus(); st.GetPrimaryStatus() != bcv1.AnchorStatus_ANCHOR_STATUS_PENDING || st.VerificationCode != nil || st.AnchoredAt != nil {
		t.Fatalf("gRPC: pending, không mã, không thời điểm: %+v", st)
	}

	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log`); n != 4 {
		t.Fatalf("nhật ký kiểm toán đọc được ngay khi TSA ngừng: %d dòng, muốn 4", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain WHERE tsa_token IS NULL
		AND tsa_authority IS NULL AND tsa_timestamp IS NULL`); n != 4 {
		t.Fatalf("bốn mắt chuỗi ghi lúc TSA ngừng không kèm dấu riêng: %d", n)
	}

	// Một lượt worker khi TSA vẫn ngừng: gom lô, đóng dấu lỗi, gửi. Không lô nào chưa có dấu được xác nhận.
	if n, err := e.worker.BuildOnce(ctx); err != nil || n != 3 {
		t.Fatalf("gom lô (g8-truoc và hai bản ghi gom): %d %v", n, err)
	}
	if err := stampSubmit(ctx, e); err == nil {
		t.Fatal("TSA ngừng: đóng dấu mức lô phải báo lỗi để thử lại")
	}
	if err := e.worker.SubmitOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE status = 'confirmed'`); n != 0 {
		t.Fatalf("không lô nào được xác nhận khi chưa có dấu mức lô: %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE tsa_token IS NULL AND status = 'pending'
		AND retry_count = 0`); n != 3 {
		t.Fatalf("ba lô (hai tức thời, một gom) nằm pending, không tính là lỗi gửi: %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != 0 {
		t.Fatalf("không có mã xác minh nào: %d", n)
	}
	for _, c := range []struct {
		rt    ledger.RecordType
		label string
	}{{ledger.RecordCaseStepChange, "g8-gom-1"}, {ledger.RecordCaseApproval, "g8-duyet"}, {ledger.RecordCaseRejection, "g8-grpc"}} {
		if st := statusOf(t, e, c.rt, c.label); st.PrimaryStatus != ledger.StatusPending || st.AnchoredAt != nil || st.VerificationCode != nil {
			t.Fatalf("%s: pending, không thời điểm, không mã: %+v", c.label, st)
		}
	}

	// TSA trở lại.
	setScenario(t, "normal")
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	if s, u := verifyAnchorStamps(t, e); s != 3 || u != 0 {
		t.Fatalf("mọi lô có dấu mức lô kiểm được trên merkle_root: %d có, %d chưa", s, u)
	}
	// Lô tức thời: merkle_root bằng record_hash nên dấu lô là dấu của chính bản ghi.
	var root, lotToken []byte
	if err := adminPool.QueryRow(ctx, `SELECT g.merkle_root, g.tsa_token FROM blockchain.blockchain_anchor g
		JOIN blockchain.anchor_record_link l ON l.anchor_id = g.id
		WHERE l.record_id = $1 AND g.anchor_mode = 'immediate'`, uuidFor("record-g8-grpc")).Scan(&root, &lotToken); err != nil {
		t.Fatal(err)
	}
	if _, err := tsa.VerifyToken(lotToken, grpcHash, e.tsa.Trust); err != nil || string(root) != string(grpcHash) {
		t.Fatalf("lô tức thời: dấu lô là dấu của record_hash: %v", err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE status = 'confirmed'`); n != 3 {
		t.Fatalf("có dấu rồi thì ba lô confirmed: %d", n)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != 5 {
		t.Fatalf("năm bản ghi đều có mã: %d", n)
	}
	for _, c := range []struct {
		rt    ledger.RecordType
		label string
	}{{ledger.RecordCaseStepChange, "g8-gom-2"}, {ledger.RecordCaseApproval, "g8-duyet"}, {ledger.RecordCaseRejection, "g8-grpc"}} {
		st := statusOf(t, e, c.rt, c.label)
		if st.PrimaryStatus != ledger.StatusConfirmed || st.AnchoredAt == nil || st.VerificationCode == nil ||
			!vcFormat.MatchString(*st.VerificationCode) {
			t.Fatalf("%s: confirmed, có thời điểm và mã: %+v", c.label, st)
		}
	}
	// Không đóng dấu bổ sung vào mắt chuỗi đã ghi (bảng chỉ thêm).
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain WHERE tsa_token IS NULL`); n != 4 {
		t.Fatalf("mắt chuỗi ghi lúc TSA ngừng giữ nguyên không token: %d", n)
	}
	// Không mất sự kiện, chuỗi nguyên vẹn.
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log`); n != 4 {
		t.Fatalf("audit_log: %d", n)
	}
	rep, err := e.verifier.RunOnce(ctx)
	if err != nil || rep.Break != nil || rep.Links != 5 || rep.Unstamped != 4 || len(rep.StampProblems) != 0 ||
		rep.AnchorsUnstamped != 0 || len(rep.AnchorStampProblems) != 0 {
		t.Fatalf("kiểm toàn vẹn: %+v %v", rep, err)
	}
}

// Store chặn xác nhận lô local_hash_chain chưa có dấu dù được gọi thẳng (phòng hai lớp với worker).
func TestStoreRefusesConfirmUnstampedLocalBatch(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	setScenario(t, "unavailable")
	handleQuick(t, e, "g8-chan", "case_approval", "immediate")
	anchors, err := e.st.UnconfirmedAnchors(ctx, ledger.NetworkLocalHashChain, 10)
	if err != nil || len(anchors) != 1 || anchors[0].Stamped {
		t.Fatalf("một lô chưa có dấu: %+v %v", anchors, err)
	}
	err = e.st.MarkReceipt(ctx, anchors[0], ledger.Receipt{Status: ledger.StatusConfirmed}, time.Now())
	if !errors.Is(err, store.ErrBatchUnstamped) {
		t.Fatalf("phải từ chối xác nhận: %v", err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE status = 'confirmed'`); n != 0 {
		t.Fatal("không lô nào confirmed")
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.verification_code`); n != 0 {
		t.Fatal("không mã giả")
	}
}
