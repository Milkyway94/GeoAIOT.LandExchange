package adminapi

import (
	"context"
	"testing"
	"time"

	bcv1 "gddd-cantho/libs/go/gen/proto/gddd/blockchain/v1"
	"gddd-cantho/services-go/blockchain/internal/grpcapi"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// REST GET /admin/ledger/status và gRPC AnchorService.GetLedgerStatus cùng nguồn, cùng giá trị (QT-AL8, T4.17):
// null ở REST là trường vắng ở proto.
func TestLedgerStatusRESTMatchesGRPC(t *testing.T) {
	old := time.Date(2026, 12, 12, 1, 0, 0, 0, time.UTC)
	chain := "1337"
	st := &fakeStore{stats: map[ledger.Network]store.LayerStats{
		ledger.NetworkLocalHashChain: {PendingRecords: 2, LastAnchored: &old},
		ledger.NetworkBesu:           {PendingRecords: 4, ChainID: &chain}}, unbatch: store.UnbatchedStats{Records: 3, Oldest: &old}}
	h, _ := newHandler(t, leader(), st)
	besu := ledger.NetworkBesu
	h.Layers, _ = ledger.Layers(ledger.NetworkLocalHashChain, &besu)

	d := body(t, do(h, "/api/v1/admin/ledger/status"))["data"].(map[string]any)
	srv := &grpcapi.Server{LedgerStatus: h.reporter(), Logger: h.Logger}
	resp, err := srv.GetLedgerStatus(context.Background(), &bcv1.GetLedgerStatusRequest{})
	if err != nil {
		t.Fatal(err)
	}
	if resp.GetPrimaryNetwork() != bcv1.AnchorNetwork_ANCHOR_NETWORK_LOCAL_HASH_CHAIN || d["primary_network"] != "local_hash_chain" ||
		resp.SecondaryNetwork == nil || resp.GetSecondaryNetwork() != bcv1.AnchorNetwork_ANCHOR_NETWORK_BESU || d["secondary_network"] != "besu" ||
		resp.GetPhaseLabel() != "Phase 2a" || d["phase_label"] != "Phase 2a" {
		t.Fatalf("đầu phản hồi lệch: REST %v, gRPC %v", d, resp)
	}
	rest := d["layers"].([]any)
	if len(rest) != 3 || len(resp.GetLayers()) != 3 {
		t.Fatalf("đúng ba lớp: REST %d, gRPC %d", len(rest), len(resp.GetLayers()))
	}
	for i, l := range resp.GetLayers() {
		m := rest[i].(map[string]any)
		if string(ledger.Networks[i]) != m["network"] || l.GetNetwork() != bcv1.AnchorNetwork(i+1) {
			t.Fatalf("thứ tự lớp: %v / %v", m, l)
		}
		if l.GetStatus() == bcv1.IntegrationStatus_INTEGRATION_STATUS_UNSPECIFIED ||
			bcv1.IntegrationStatus_name[int32(l.GetStatus())] != "INTEGRATION_STATUS_"+upper(m["status"].(string)) {
			t.Fatalf("status lệch: REST %v, gRPC %v", m["status"], l.GetStatus())
		}
		if float64(l.GetPendingCount()) != m["pending_count"] {
			t.Fatalf("pending_count lệch: REST %v, gRPC %d", m["pending_count"], l.GetPendingCount())
		}
		if (l.Role == nil) != (m["role"] == nil) || (l.ChainId == nil) != (m["chain_id"] == nil) ||
			(l.Consensus == nil) != (m["consensus"] == nil) || (l.ValidatorCount == nil) != (m["validator_count"] == nil) ||
			(l.ValidatorsOnline == nil) != (m["validators_online"] == nil) || (l.LastAnchoredAt == nil) != (m["last_anchored_at"] == nil) ||
			(l.OldestPendingAt == nil) != (m["oldest_pending_at"] == nil) {
			t.Fatalf("trường vắng ở proto phải là null ở REST: REST %v, gRPC %v", m, l)
		}
	}
	local, besuL, nda := resp.GetLayers()[0], resp.GetLayers()[1], resp.GetLayers()[2]
	if local.GetRole() != bcv1.AnchorRole_ANCHOR_ROLE_PRIMARY || local.GetPendingCount() != 5 || local.ChainId != nil ||
		local.GetOldestPendingAt().AsTime() != old {
		t.Fatalf("lớp 1: %v", local)
	}
	if besuL.GetRole() != bcv1.AnchorRole_ANCHOR_ROLE_SECONDARY || besuL.GetPendingCount() != 7 || besuL.GetChainId() != chain {
		t.Fatalf("lớp Besu ghi kép: %v", besuL)
	}
	if nda.Role != nil || nda.GetStatus() != bcv1.IntegrationStatus_INTEGRATION_STATUS_NOT_CONNECTED || nda.GetPendingCount() != 0 {
		t.Fatalf("lớp chưa có vai trò: role vắng, not_connected, chờ 0 (QT-AL2): %v", nda)
	}
}

func upper(s string) string {
	b := []byte(s)
	for i, c := range b {
		if c >= 'a' && c <= 'z' {
			b[i] = c - 32
		}
	}
	return string(b)
}
