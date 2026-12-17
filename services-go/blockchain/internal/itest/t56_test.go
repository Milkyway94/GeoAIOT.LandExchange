//go:build integration

package itest

import (
	"context"
	"encoding/json"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/ethereum/go-ethereum/common"
	"github.com/google/uuid"
	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/services-go/blockchain/internal/contractmon"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/outbox"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Task T5.6: cảnh báo ledger_unknown_anchor qua hộp thư ra, bên tiêu thụ ghi đúng một dòng audit_log.

// relayAlerts đọc (và đánh dấu đã phát) các sự kiện security.alert_raised trong hộp thư ra.
func relayAlerts(t *testing.T, st *store.Store) []store.Outbox {
	t.Helper()
	var out []store.Outbox
	if _, err := st.RelayBatch(context.Background(), 100, func(_ context.Context, e store.Outbox) error {
		if e.EventName == "security.alert_raised" {
			out = append(out, e)
		}
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	return out
}

func validateAlertV2(t *testing.T, ev store.Outbox) {
	t.Helper()
	raw, err := json.Marshal(outbox.ToEnvelope(ev))
	if err != nil {
		t.Fatal(err)
	}
	path, err := filepath.Abs(filepath.Join("..", "..", "..", "..", "contracts", "events", "schemas", "security.alert_raised.v2.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	schema, err := c.Compile(path)
	if err != nil {
		t.Fatal(err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := schema.Validate(doc); err != nil {
		t.Fatalf("sự kiện không khớp schema v2: %v\n%s", err, raw)
	}
}

// consumeAlert cho bên tiêu thụ xử lý sự kiện hai lần (phát lại) và trả số dòng audit_log của event_id.
func consumeAlert(t *testing.T, st *store.Store, ev store.Outbox) int {
	t.Helper()
	h := &ingest.AlertHandler{Store: st, Backoff: func(int) time.Duration { return 0 }, Logger: discard()}
	for range 2 {
		if err := h.Handle(context.Background(), outbox.ToEnvelope(ev)); err != nil {
			t.Fatal(err)
		}
	}
	return queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE source_event_id = $1
		AND action_code = 'security.alert.ledger_unknown_anchor' AND category = 'integration' AND result = 'needs_review'
		AND actor_kind = 'system' AND source_service = 'blockchain-service' AND admin_unit_code IS NULL
		AND details->>'severity' = 'critical' AND action_label = 'Lô trên hợp đồng ghi mốc không có bản ghi tại sàn'`, ev.ID)
}

// PostgreSQL thật: cùng event_id ghi hộp thư ra một lần (ON CONFLICT), bên tiêu thụ ghi một dòng audit_log
// (phân vùng theo occurred_at = anchoredAt), phát lại không sinh dòng thứ hai.
func TestUnknownAnchorAlertOnPostgres(t *testing.T) {
	reset(t)
	ctx := context.Background()
	st := openStore(t)
	contract := common.HexToAddress("0x00000000000000000000000000000000000000c1")
	group := uuid.NewString()
	info := ledger.ContractAnchor{Seq: 3, MerkleRoot: make([]byte, 32), EventCount: 1, BlockNumber: 42,
		AnchoredAt: time.Now().UTC().Add(-time.Hour).Truncate(time.Second), Submitter: common.HexToAddress("0x0e")}
	ev, err := contractmon.UnknownAnchorAlert("92612", contract, 3, group, info)
	if err != nil {
		t.Fatal(err)
	}
	for i, want := range []bool{true, false} {
		if ins, err := st.InsertOutboxOnce(ctx, ev); err != nil || ins != want {
			t.Fatalf("lần %d: inserted %v %v", i+1, ins, err)
		}
	}
	got := relayAlerts(t, st)
	if len(got) != 1 || got[0].ID != ev.ID || !got[0].OccurredAt.Equal(info.AnchoredAt) {
		t.Fatalf("hộp thư ra phải có đúng một cảnh báo: %+v", got)
	}
	validateAlertV2(t, got[0])
	// Sau khi đã phát (published_at có giá trị), ghi lại cùng event_id vẫn không thêm dòng.
	if ins, err := st.InsertOutboxOnce(ctx, ev); err != nil || ins {
		t.Fatalf("đã phát rồi không ghi lại: %v %v", ins, err)
	}
	if n := consumeAlert(t, st, got[0]); n != 1 {
		t.Fatalf("muốn đúng một dòng audit_log, được %d", n)
	}
}

// Với mạng thử Besu thật: lô ghi thẳng lên hợp đồng (không qua sàn) sinh đúng một cảnh báo
// ledger_unknown_anchor đúng schema v2, kể cả sau khởi động lại; bên tiêu thụ ghi một dòng audit_log.
func TestBesuUnknownAnchorAlert(t *testing.T) {
	n := besuNetwork(t)
	a := n.adapter(t)
	besu := ledger.NetworkBesu
	e := newEnvWith(t, ledger.NetworkLocalHashChain, &besu, a)
	ctx := context.Background()

	ingestLabels(t, e, "t56", 2)
	group := latestGroup(t)
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	r := &contractmon.Reconciler{Store: e.st, Chain: a, Alerts: e.st, Logger: discard()}
	if orphans, err := r.RunOnce(ctx); err != nil || len(orphans) != 0 {
		t.Fatalf("lô của sàn có dòng blockchain_anchor: %+v %v", orphans, err)
	}
	relayAlerts(t, e.st)

	// Ghi thẳng một lô lên hợp đồng bằng khoá ký (không có dòng blockchain_anchor).
	an, err := e.st.GroupPrimary(ctx, group)
	if err != nil {
		t.Fatal(err)
	}
	b, err := e.st.BatchOf(ctx, an)
	if err != nil {
		t.Fatal(err)
	}
	foreign := b
	foreign.GroupID = uuid.NewString()
	h := recordHashOf("lo-la-t56-" + foreign.GroupID)
	foreign.Leaves = []ledger.Leaf{{Seq: 1, RecordType: ledger.RecordCaseStepChange, RecordID: uuid.NewString(), RecordHash: h}}
	foreign.MerkleRoot = h
	foreign.TxHash, foreign.ChainID = nil, nil
	if _, err := a.Submit(ctx, foreign); err != nil {
		t.Fatal(err)
	}
	for range 2 {
		if orphans, err := r.RunOnce(ctx); err != nil || len(orphans) != 1 || orphans[0].GroupID != foreign.GroupID {
			t.Fatalf("lô lạ phải bị báo: %+v %v", orphans, err)
		}
	}
	restarted := &contractmon.Reconciler{Store: e.st, Chain: a, Alerts: e.st, Logger: discard()}
	if _, err := restarted.RunOnce(ctx); err != nil {
		t.Fatal(err)
	}
	alerts := relayAlerts(t, e.st)
	if len(alerts) != 1 {
		t.Fatalf("một lô lạ một cảnh báo, được %d", len(alerts))
	}
	ev := alerts[0]
	wantID, _ := contractmon.UnknownAnchorEventID(n.chainID.String(), n.contract, foreign.GroupID)
	info, found, err := a.AnchorInfo(ctx, foreign.GroupID)
	if err != nil || !found {
		t.Fatalf("getAnchor: %v %v", found, err)
	}
	if ev.ID != wantID || ev.AggregateID != wantID || !ev.OccurredAt.Equal(info.AnchoredAt) {
		t.Fatalf("event_id/occurred_at sai: %+v", ev)
	}
	validateAlertV2(t, ev)
	var p struct {
		Details map[string]any `json:"details"`
	}
	if err := json.Unmarshal(ev.Payload, &p); err != nil {
		t.Fatal(err)
	}
	if p.Details["anchor_group_id"] != foreign.GroupID || p.Details["contract_address"] != ledger.AddressHex(n.contract) ||
		p.Details["submitter_address"] != strings.ToLower(n.info["BESU_SIGNER_ADDRESS"]) || p.Details["seq"] != float64(info.Seq) {
		t.Fatalf("details sai: %v", p.Details)
	}
	if c := consumeAlert(t, e.st, ev); c != 1 {
		t.Fatalf("muốn đúng một dòng audit_log, được %d", c)
	}
}
