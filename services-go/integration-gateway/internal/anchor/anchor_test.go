package anchor

import (
	"context"
	"net"
	"testing"
	"time"

	"google.golang.org/grpc"
	"google.golang.org/grpc/credentials/insecure"
	"google.golang.org/protobuf/proto"
	"google.golang.org/protobuf/types/known/timestamppb"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
)

func key(id string) *bcv1.LedgerRecordKey {
	return &bcv1.LedgerRecordKey{RecordType: bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SYNC_ERROR_RESOLUTION, RecordId: id}
}

func ledger(role bcv1.AnchorRole, st bcv1.AnchorStatus, tx *string) *bcv1.LedgerAnchor {
	return &bcv1.LedgerAnchor{AnchorId: "a-" + role.String(), AnchorGroupId: "g", AnchorMode: bcv1.AnchorMode_ANCHOR_MODE_BATCH,
		Network: bcv1.AnchorNetwork_ANCHOR_NETWORK_BESU, AnchorRole: role, Status: st,
		CrossCheckStatus: bcv1.AnchorCrossCheckStatus_ANCHOR_CROSS_CHECK_STATUS_NOT_APPLICABLE, MerkleRoot: []byte{1},
		EventCount: 2, TxHash: tx, ConfirmedAt: timestamppb.New(time.Unix(0, 0))}
}

func TestFromStatus(t *testing.T) {
	// Chưa vào lô: chỉ trạng thái pending, không chi tiết lô.
	ref, ok := FromStatus(&bcv1.RecordAnchorStatus{Record: key("x"), PrimaryStatus: bcv1.AnchorStatus_ANCHOR_STATUS_PENDING})
	if !ok || ref.Status != "pending" || ref.Detail != nil {
		t.Fatalf("%+v %v", ref, ok)
	}
	// Chọn lô primary, bỏ lô secondary.
	ref, ok = FromStatus(&bcv1.RecordAnchorStatus{Record: key("x"), PrimaryStatus: bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED,
		Anchors: []*bcv1.LedgerAnchor{ledger(bcv1.AnchorRole_ANCHOR_ROLE_SECONDARY, bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED, proto.String("0xs")),
			ledger(bcv1.AnchorRole_ANCHOR_ROLE_PRIMARY, bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED, proto.String("0xp"))}})
	if !ok || ref.Status != "confirmed" || ref.Detail == nil || *ref.Detail.TxHash != "0xp" || ref.Detail.Role != "primary" ||
		ref.Detail.Network != "besu" || ref.Detail.Mode != "batch" || ref.Detail.CrossCheck != "not_applicable" {
		t.Fatalf("%+v", ref.Detail)
	}
	// Chỉ có secondary: không dựng lô, giữ trạng thái primary.
	ref, ok = FromStatus(&bcv1.RecordAnchorStatus{Record: key("x"), PrimaryStatus: bcv1.AnchorStatus_ANCHOR_STATUS_SUBMITTED,
		Anchors: []*bcv1.LedgerAnchor{ledger(bcv1.AnchorRole_ANCHOR_ROLE_SECONDARY, bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED, nil)}})
	if !ok || ref.Status != "submitted" || ref.Detail != nil {
		t.Fatalf("%+v", ref)
	}
	// UNSPECIFIED: không đoán.
	if _, ok := FromStatus(&bcv1.RecordAnchorStatus{Record: key("x")}); ok {
		t.Fatal("primary_status UNSPECIFIED phải bị bỏ")
	}
	bad := ledger(bcv1.AnchorRole_ANCHOR_ROLE_PRIMARY, bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED, nil)
	bad.Network = bcv1.AnchorNetwork_ANCHOR_NETWORK_UNSPECIFIED
	if _, ok := FromStatus(&bcv1.RecordAnchorStatus{Record: key("x"), PrimaryStatus: bcv1.AnchorStatus_ANCHOR_STATUS_CONFIRMED,
		Anchors: []*bcv1.LedgerAnchor{bad}}); ok {
		t.Fatal("network UNSPECIFIED phải bị bỏ")
	}
}

type fakeServer struct {
	bcv1.UnimplementedAnchorServiceServer
	sizes []int
}

func (f *fakeServer) BatchGetRecordAnchorStatus(_ context.Context, r *bcv1.BatchGetRecordAnchorStatusRequest) (*bcv1.BatchGetRecordAnchorStatusResponse, error) {
	f.sizes = append(f.sizes, len(r.GetRecords()))
	var out []*bcv1.RecordAnchorStatus
	for _, k := range r.GetRecords() {
		if k.GetRecordType() != bcv1.LedgerRecordType_LEDGER_RECORD_TYPE_SYNC_ERROR_RESOLUTION {
			continue
		}
		if k.GetRecordId() == "MISSING" {
			continue
		}
		out = append(out, &bcv1.RecordAnchorStatus{Record: k, PrimaryStatus: bcv1.AnchorStatus_ANCHOR_STATUS_PENDING})
	}
	return &bcv1.BatchGetRecordAnchorStatusResponse{Statuses: out}, nil
}

// GRPCReader gửi record_type SYNC_ERROR_RESOLUTION, chia lô tối đa 100 khoá.
func TestGRPCReaderBatches(t *testing.T) {
	lis, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	fs := &fakeServer{}
	gs := grpc.NewServer()
	bcv1.RegisterAnchorServiceServer(gs, fs)
	go func() { _ = gs.Serve(lis) }()
	defer gs.Stop()
	conn, err := grpc.NewClient(lis.Addr().String(), grpc.WithTransportCredentials(insecure.NewCredentials()))
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = conn.Close() }()
	ids := make([]string, 0, 150)
	for i := 0; i < 149; i++ {
		ids = append(ids, "id-"+string(rune('a'+i%26))+string(rune('a'+i/26)))
	}
	ids = append(ids, "MISSING")
	got, err := NewGRPCReader(conn).SyncErrorResolutions(context.Background(), ids)
	if err != nil {
		t.Fatal(err)
	}
	if len(fs.sizes) != 2 || fs.sizes[0] != 100 || fs.sizes[1] != 50 || len(got) != 149 || got["MISSING"] != nil ||
		got["id-aa"].Status != "pending" {
		t.Fatalf("%v %d", fs.sizes, len(got))
	}
}
