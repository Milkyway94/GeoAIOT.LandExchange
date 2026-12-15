//go:build integration

package itest

import (
	"context"
	"testing"
	"time"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/grpcapi"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/ledgerstatus"
	"gddd-cantho/services-go/blockchain/internal/tsa"
	"gddd-cantho/services-go/blockchain/internal/verify"

	"google.golang.org/protobuf/types/known/timestamppb"
)

// Task T4.17 trên CSDL thật (blockchain V008): setting_change và complaint_response nhận qua sự kiện và gRPC, ghi
// theo lô (không thuộc tập bắt buộc tức thời), vào chuỗi, gom lô,
// được xác nhận; GetLedgerStatus đọc cùng nguồn với REST và phản ánh hàng chờ trước, sau khi gom (QT-AL8).
func TestSettingAndComplaintBatchedAndLedgerStatus(t *testing.T) {
	e := newEnv(t, ledger.NetworkLocalHashChain, nil)
	ctx := context.Background()
	if err := e.handler.Handle(ctx, event("t417-cauhinh", "config_change", "setting_change", "batch")); err != nil {
		t.Fatalf("setting_change qua audit.entry_recorded: %v", err)
	}
	srv := &grpcapi.Server{Store: e.st, TSA: &tsa.LinkStamper{TSA: e.tsa, Cooldown: time.Minute},
		Verify:       &verify.Service{Resolver: verify.TableResolver{Codes: e.st}, Store: e.st, Registry: e.registry},
		LedgerStatus: &ledgerstatus.Reporter{Stats: e.st, Registry: e.registry, Layers: e.layers, Logger: discard()},
		Layers:       e.layers, Immediate: map[ledger.RecordType]bool{}, Pepper: []byte(pepper), Logger: discard()}
	for _, rt := range ledger.MandatoryImmediate {
		srv.Immediate[rt] = true
	}
	resp, err := srv.SubmitAnchorRecord(ctx, &bcv1.SubmitAnchorRecordRequest{
		Record:      &bcv1.LedgerRecordKey{RecordType: bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_COMPLAINT_RESPONSE, RecordId: uuidFor("record-t417-traloi")},
		SourceTable: "transaction.complaint_response", RecordHash: recordHashOf("t417-traloi"), CanonicalizationVersion: 1,
		AnchorMode: bcv1.AnchorMode_ANCHOR_MODE_BATCH, OccurredAt: timestamppb.Now()})
	if err != nil {
		t.Fatalf("complaint_response qua gRPC: %v", err)
	}
	if st := resp.GetStatus(); st.GetPrimaryStatus() != bcv1.AnchorStatus_ANCHOR_STATUS_PENDING || st.VerificationCode != nil {
		t.Fatalf("chưa gom lô: pending, không mã: %+v", st)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.transaction_hash_chain
		WHERE record_type IN ('setting_change', 'complaint_response')`); n != 2 {
		t.Fatalf("hai mắt chuỗi loại mới: %d", n)
	}

	before, err := srv.GetLedgerStatus(ctx, &bcv1.GetLedgerStatusRequest{})
	if err != nil {
		t.Fatal(err)
	}
	local := before.GetLayers()[0]
	if before.GetPrimaryNetwork() != bcv1.AnchorNetwork_ANCHOR_NETWORK_LOCAL_HASH_CHAIN || before.GetPhaseLabel() != "Phase 1" ||
		before.SecondaryNetwork != nil || len(before.GetLayers()) != 3 || local.GetPendingCount() != 2 || local.OldestPendingAt == nil ||
		local.GetStatus() != bcv1.IntegrationStatus_INTEGRATION_STATUS_HEALTHY || local.ChainId != nil || local.Consensus != nil {
		t.Fatalf("trước gom lô: %v", before)
	}

	if n, err := e.worker.BuildOnce(ctx); err != nil || n != 2 {
		t.Fatalf("hai bản ghi vào một lô gom: %d %v", n, err)
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.blockchain_anchor WHERE anchor_mode = 'batch'`); n != 1 {
		t.Fatalf("đúng một lô gom (một lớp primary): %d", n)
	}
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	after, err := srv.GetLedgerStatus(ctx, &bcv1.GetLedgerStatusRequest{})
	if err != nil {
		t.Fatal(err)
	}
	if l := after.GetLayers()[0]; l.GetPendingCount() != 0 || l.LastAnchoredAt == nil || l.OldestPendingAt != nil {
		t.Fatalf("sau xác nhận: chờ 0, có lần ghi mốc gần nhất: %v", l)
	}
	for _, label := range []string{"t417-cauhinh", "t417-traloi"} {
		rt := ledger.RecordSettingChange
		if label == "t417-traloi" {
			rt = ledger.RecordComplaintResponse
		}
		if st := statusOf(t, e, rt, label); st.PrimaryStatus != ledger.StatusConfirmed || st.VerificationCode == nil {
			t.Fatalf("%s: confirmed, có mã thật: %+v", label, st)
		}
	}
}
