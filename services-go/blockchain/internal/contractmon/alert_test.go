package contractmon

import (
	"context"
	"encoding/json"
	"fmt"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/ethereum/go-ethereum/common"
	"github.com/google/uuid"
	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/outbox"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// fakeSink giả lập hộp thư ra: khoá chính id, ON CONFLICT (id) DO NOTHING như InsertOutboxOnce.
type fakeSink struct {
	mu   sync.Mutex
	rows map[string]store.Outbox
	fail error
}

func (f *fakeSink) InsertOutboxOnce(_ context.Context, e store.Outbox) (bool, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	if f.fail != nil {
		return false, f.fail
	}
	if f.rows == nil {
		f.rows = map[string]store.Outbox{}
	}
	if _, ok := f.rows[e.ID]; ok {
		return false, nil
	}
	f.rows[e.ID] = e
	return true, nil
}

// event_id theo docs/09 mục 9.5: UUIDv5 NameSpaceURL của "ledger_unknown_anchor:<chain_id>:<hợp đồng>:<lô>",
// địa chỉ và uuid chữ thường bất kể dạng đầu vào.
func TestUnknownAnchorEventIDFollowsDocs(t *testing.T) {
	addr := common.HexToAddress("0x5FbDB2315678afecb367f032d93F642f64180aa3")
	group := "0190A1B2-0000-7000-8000-0000000000E1"
	got, err := UnknownAnchorEventID("92612", addr, group)
	if err != nil {
		t.Fatal(err)
	}
	name := "ledger_unknown_anchor:92612:0x5fbdb2315678afecb367f032d93f642f64180aa3:0190a1b2-0000-7000-8000-0000000000e1"
	if want := uuid.NewSHA1(uuid.NameSpaceURL, []byte(name)).String(); got != want {
		t.Fatalf("event_id %s, muốn %s", got, want)
	}
	if uuid.NameSpaceURL.String() != "6ba7b811-9dad-11d1-80b4-00c04fd430c8" || uuid.MustParse(got).Version() != 5 {
		t.Fatal("phải là UUIDv5 với namespace NameSpaceURL")
	}
	if other, _ := UnknownAnchorEventID("1", addr, group); other == got {
		t.Fatal("khác chain id phải khác event_id")
	}
	if _, err := UnknownAnchorEventID("92612", addr, "khong-phai-uuid"); err == nil {
		t.Fatal("anchor_group_id không phải uuid phải lỗi")
	}
}

func validateAlertSchema(t *testing.T, ev store.Outbox) {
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
		t.Fatalf("biên dịch schema: %v", err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := schema.Validate(doc); err != nil {
		t.Fatalf("sự kiện không khớp schema v2: %v\n%s", err, raw)
	}
}

// Lô lạ: một cảnh báo ledger_unknown_anchor đúng schema v2, lượt sau và sau khởi động lại không phát dòng
// mới; bên tiêu thụ ghi đúng một dòng audit_log critical/integration/needs_review.
func TestReconcilerRaisesUnknownAnchorAlertOnce(t *testing.T) {
	s := newSim(t)
	s.mine(t)
	a := s.adapter(t, s.addr)
	ctx := ctxT(t)
	known, foreign := batch(t, "cua-san"), batch(t, "la")
	for _, b := range []ledger.Batch{known, foreign} {
		if _, err := a.Submit(ctx, b); err != nil {
			t.Fatal(err)
		}
	}
	st := &fakeStore{groups: map[string]bool{known.GroupID: true}}
	sink := &fakeSink{}
	r := &Reconciler{Store: st, Chain: a, Alerts: sink, Logger: discard()}
	for range 2 {
		if orphans, err := r.RunOnce(ctx); err != nil || len(orphans) != 1 {
			t.Fatalf("muốn một lô lạ: %+v %v", orphans, err)
		}
	}
	// Khởi động lại: con trỏ về 0, cùng event_id nên hộp thư ra không thêm dòng.
	restarted := &Reconciler{Store: st, Chain: a, Alerts: sink, Logger: discard()}
	if _, err := restarted.RunOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if len(sink.rows) != 1 {
		t.Fatalf("một lô lạ một sự kiện, được %d", len(sink.rows))
	}
	wantID, _ := UnknownAnchorEventID(s.chainID.String(), s.addr, foreign.GroupID)
	ev, ok := sink.rows[wantID]
	if !ok {
		t.Fatalf("event_id phải là UUIDv5 của lô lạ: %v", sink.rows)
	}
	validateAlertSchema(t, ev)
	info, found, err := a.AnchorInfo(ctx, foreign.GroupID)
	if err != nil || !found {
		t.Fatalf("getAnchor: %v %v", found, err)
	}
	if ev.AggregateType != "audit_log" || ev.AggregateID != ev.ID || ev.ActorKind != "system" || ev.ActorID != nil ||
		ev.EventVersion != 2 || !ev.OccurredAt.Equal(info.AnchoredAt) || ev.OccurredAt.IsZero() {
		t.Fatalf("vỏ sự kiện sai: %+v", ev)
	}
	var p map[string]any
	if err := json.Unmarshal(ev.Payload, &p); err != nil {
		t.Fatal(err)
	}
	if _, has := p["admin_unit_code"]; has || p["client_ip_hash"] != nil || p["alert_code"] != "ledger_unknown_anchor" {
		t.Fatalf("payload sai: %s", ev.Payload)
	}
	d := p["details"].(map[string]any)
	want := map[string]any{"network": "besu", "chain_id": s.chainID.String(), "contract_address": ledger.AddressHex(s.addr),
		"seq": float64(1), "anchor_group_id": foreign.GroupID, "merkle_root": fmt.Sprintf("%x", foreign.MerkleRoot),
		"event_count": float64(1), "block_number": float64(info.BlockNumber), "submitter_address": ledger.AddressHex(info.Submitter)}
	for k, v := range want {
		if d[k] != v {
			t.Fatalf("details.%s = %v, muốn %v", k, d[k], v)
		}
	}
	if len(d) != len(want) {
		t.Fatalf("details thừa trường: %v", d)
	}

	// Bên tiêu thụ (chính service): một dòng audit_log, phát lại không sinh dòng thứ hai.
	audit := &fakeStore{}
	h := &ingest.AlertHandler{Store: audit, Backoff: func(int) time.Duration { return 0 }, Logger: discard()}
	for range 2 {
		if err := h.Handle(ctx, outbox.ToEnvelope(ev)); err != nil {
			t.Fatal(err)
		}
	}
	if audit.inserts != 1 {
		t.Fatalf("một lô lạ một dòng audit_log, được %d", audit.inserts)
	}
	row := audit.audit[ev.ID]
	var rd map[string]any
	_ = json.Unmarshal(row.Details, &rd)
	if row.ActionCode != "security.alert.ledger_unknown_anchor" || row.Category != "integration" ||
		row.Result != "needs_review" || row.SourceService != "blockchain-service" || rd["severity"] != "critical" ||
		row.ActionLabel != "Lô trên hợp đồng ghi mốc không có bản ghi tại sàn" || row.AdminUnitCode != nil ||
		!row.OccurredAt.Equal(info.AnchoredAt) || row.ActorKind != "system" {
		t.Fatalf("dòng audit_log sai: %+v", row)
	}
}

// Ghi hộp thư ra lỗi: RunOnce báo lỗi, lượt sau thử lại; thiếu Alerts là lỗi (không có đường tắt cảnh báo).
func TestReconcilerRetriesAlertAndRequiresSink(t *testing.T) {
	s := newSim(t)
	s.mine(t)
	a := s.adapter(t, s.addr)
	ctx := ctxT(t)
	foreign := batch(t, "la")
	if _, err := a.Submit(ctx, foreign); err != nil {
		t.Fatal(err)
	}
	st := &fakeStore{groups: map[string]bool{}}
	sink := &fakeSink{fail: fmt.Errorf("mất kết nối")}
	r := &Reconciler{Store: st, Chain: a, Alerts: sink, Logger: discard()}
	if orphans, err := r.RunOnce(ctx); err == nil || len(orphans) != 1 {
		t.Fatalf("ghi cảnh báo lỗi phải báo lỗi và vẫn trả lô lạ: %+v %v", orphans, err)
	}
	sink.fail = nil
	if _, err := r.RunOnce(ctx); err != nil || len(sink.rows) != 1 {
		t.Fatalf("lượt sau phải phát được: %v %d", err, len(sink.rows))
	}
	noSink := &Reconciler{Store: st, Chain: a, Logger: discard()}
	if orphans, err := noSink.RunOnce(ctx); err == nil || len(orphans) != 1 {
		t.Fatalf("thiếu Alerts phải lỗi: %v", err)
	}
}
