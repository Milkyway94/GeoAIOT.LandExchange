package contractmon

import (
	"context"
	"crypto/ecdsa"
	"crypto/sha256"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"math/big"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/core/types"
	"github.com/ethereum/go-ethereum/crypto"
	"github.com/ethereum/go-ethereum/ethclient/simulated"
	"github.com/google/uuid"

	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/ledger/anchorregistry"
	"gddd-cantho/services-go/blockchain/internal/merkle"
	"gddd-cantho/services-go/blockchain/internal/store"
)

func discard() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

// sim là backend simulated của go-ethereum với AnchorRegistry đã deploy (khoá quản trị, khoá ký riêng).
type sim struct {
	backend *simulated.Backend
	client  simulated.Client
	admin   *ecdsa.PrivateKey
	writer  *ecdsa.PrivateKey
	other   *ecdsa.PrivateKey
	chainID *big.Int
	addr    common.Address
}

func newSim(t *testing.T) *sim {
	t.Helper()
	keys := make([]*ecdsa.PrivateKey, 3)
	alloc := types.GenesisAlloc{}
	for i := range keys {
		k, err := crypto.GenerateKey()
		if err != nil {
			t.Fatal(err)
		}
		keys[i] = k
		alloc[crypto.PubkeyToAddress(k.PublicKey)] = types.Account{Balance: new(big.Int).Lsh(big.NewInt(1), 100)}
	}
	b := simulated.NewBackend(alloc)
	t.Cleanup(func() { _ = b.Close() })
	s := &sim{backend: b, client: b.Client(), admin: keys[0], writer: keys[1], other: keys[2]}
	ctx := ctxT(t)
	id, err := s.client.ChainID(ctx)
	if err != nil {
		t.Fatal(err)
	}
	s.chainID = id
	s.addr = s.deploy(t)
	return s
}

func (s *sim) deploy(t *testing.T) common.Address {
	t.Helper()
	res, err := ledger.DeployAnchorRegistry(ctxT(t), s.client, s.chainID, s.admin, crypto.PubkeyToAddress(s.writer.PublicKey),
		nil, func() { s.backend.Commit() })
	if err != nil {
		t.Fatal(err)
	}
	return res.Contract
}

// mine đào khối định kỳ (simulated chỉ đào khi Commit).
func (s *sim) mine(t *testing.T) {
	t.Helper()
	ctx, cancel := context.WithCancel(context.Background())
	var wg sync.WaitGroup
	wg.Add(1)
	go func() {
		defer wg.Done()
		tick := time.NewTicker(20 * time.Millisecond)
		defer tick.Stop()
		for {
			select {
			case <-ctx.Done():
				return
			case <-tick.C:
				s.backend.Commit()
			}
		}
	}()
	t.Cleanup(func() { cancel(); wg.Wait() })
}

func (s *sim) adapter(t *testing.T, contract common.Address) *ledger.BesuAdapter {
	t.Helper()
	a, err := ledger.NewBesuAdapter(ledger.BesuConfig{ChainID: s.chainID, Contract: contract, Confirmations: 1,
		ReceiptTimeout: 5 * time.Second, CallTimeout: 2 * time.Second, RPCRetry: []time.Duration{time.Millisecond},
		PollInterval: 10 * time.Millisecond}, s.client, s.writer, discard())
	if err != nil {
		t.Fatal(err)
	}
	return a
}

func ctxT(t *testing.T) context.Context {
	t.Helper()
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	t.Cleanup(cancel)
	return ctx
}

func batch(t *testing.T, label string) ledger.Batch {
	t.Helper()
	h := sha256.Sum256([]byte(label + time.Now().String()))
	root, err := merkle.Root([][]byte{h[:]})
	if err != nil {
		t.Fatal(err)
	}
	return ledger.Batch{AnchorID: uuid.NewString(), GroupID: uuid.NewString(), Mode: ledger.ModeBatch, MerkleRoot: root,
		Leaves: []ledger.Leaf{{Seq: 1, RecordType: ledger.RecordCaseStepChange, RecordID: uuid.NewString(), RecordHash: h[:]}}}
}

// fakeStore giả lập phần store: lô Besu đã xác nhận, dòng blockchain_anchor, audit_log khử trùng theo
// source_event_id như RecordAudit.
type fakeStore struct {
	mu        sync.Mutex
	confirmed []string
	groups    map[string]bool
	audit     map[string]canon.AuditRow
	inserts   int
}

func (f *fakeStore) RecentConfirmedGroups(_ context.Context, _ ledger.Network, _ string, limit int) ([]string, error) {
	return f.confirmed[:min(limit, len(f.confirmed))], nil
}

func (f *fakeStore) ExistingGroups(_ context.Context, _ ledger.Network, ids []string) (map[string]bool, error) {
	out := map[string]bool{}
	for _, id := range ids {
		out[id] = f.groups[id]
	}
	return out, nil
}

func (f *fakeStore) LastContractEventBlock(_ context.Context, chainID, contract string) (uint64, bool, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	var best uint64
	found := false
	for _, r := range f.audit {
		var d map[string]any
		_ = json.Unmarshal(r.Details, &d)
		if d["chain_id"] == chainID && d["contract_address"] == contract {
			n := uint64(d["block_number"].(float64))
			if !found || n > best {
				best, found = n, true
			}
		}
	}
	return best, found, nil
}

func (f *fakeStore) RecordAudit(_ context.Context, row canon.AuditRow, _ *store.ChainEntry, _ []ledger.Layer) (store.AuditOutcome, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	if f.audit == nil {
		f.audit = map[string]canon.AuditRow{}
	}
	if _, ok := f.audit[*row.SourceEventID]; ok {
		return store.AuditOutcome{Duplicate: true}, nil
	}
	f.audit[*row.SourceEventID] = row
	f.inserts++
	return store.AuditOutcome{}, nil
}

// Đổi GDDD_BESU_CONTRACT_ADDRESS trên môi trường đã có lô: hợp đồng mới không có lô nào, từ chối khởi động.
func TestGuardRejectsContractWithoutRecordedBatches(t *testing.T) {
	s := newSim(t)
	freshAddr := s.deploy(t) // trước s.mine: Commit của simulated không chạy đồng thời được
	s.mine(t)
	a := s.adapter(t, s.addr)
	ctx := ctxT(t)
	b1, b2 := batch(t, "a"), batch(t, "b")
	for _, b := range []ledger.Batch{b1, b2} {
		if _, err := a.Submit(ctx, b); err != nil {
			t.Fatal(err)
		}
	}
	st := &fakeStore{confirmed: []string{b2.GroupID, b1.GroupID}}
	if err := (&Guard{Store: st, Chain: a, Logger: discard()}).Check(ctx); err != nil {
		t.Fatalf("hợp đồng đúng: %v", err)
	}
	fresh := s.adapter(t, freshAddr)
	g := &Guard{Store: st, Chain: fresh, Logger: discard()}
	err := g.Check(ctx)
	if !errors.Is(err, ErrContractMismatch) || !strings.Contains(err.Error(), "GDDD_BESU_CONTRACT_ADDRESS") {
		t.Fatalf("hợp đồng mới không có lô: muốn ErrContractMismatch, được %v", err)
	}
	if err := g.Ready(ctx); !errors.Is(err, ErrContractMismatch) {
		t.Fatalf("Ready phải giữ lô Besu chờ khi hợp đồng sai: %v", err)
	}
	noCode := s.adapter(t, common.HexToAddress("0x00000000000000000000000000000000000000ee"))
	if err := (&Guard{Store: st, Chain: noCode, Logger: discard()}).Check(ctx); !errors.Is(err, ErrContractMismatch) {
		t.Fatalf("địa chỉ không có mã hợp đồng: muốn ErrContractMismatch, được %v", err)
	}
	// Thiếu một phần là sự cố toàn vẹn, không phải đổi cấu hình: không chặn khởi động.
	partial := &fakeStore{confirmed: []string{b1.GroupID, uuid.NewString()}}
	if err := (&Guard{Store: partial, Chain: a, Logger: discard()}).Check(ctx); err != nil {
		t.Fatalf("thiếu một phần không chặn khởi động: %v", err)
	}
	// Môi trường chưa có lô Besu: đổi hợp đồng không ảnh hưởng.
	if err := (&Guard{Store: &fakeStore{}, Chain: fresh, Logger: discard()}).Check(ctx); err != nil {
		t.Fatalf("chưa có lô: %v", err)
	}
}

// Sự kiện quản trị thành dòng audit_log ledger.contract.*; đọc lại (khởi động lại) không sinh dòng thứ hai.
func TestAdminWatcherRecordsEventsOnce(t *testing.T) {
	s := newSim(t)
	ctx := ctxT(t)
	reg, err := anchorregistry.NewAnchorRegistry(s.addr, s.client)
	if err != nil {
		t.Fatal(err)
	}
	adminOpts, _ := bind.NewKeyedTransactorWithChainID(s.admin, s.chainID)
	otherAddr := crypto.PubkeyToAddress(s.other.PublicKey)
	if _, err := reg.AddWriter(adminOpts, otherAddr); err != nil {
		t.Fatal(err)
	}
	s.backend.Commit()
	a := s.adapter(t, s.addr)
	st := &fakeStore{}
	w := &AdminWatcher{Store: st, Chain: a, Logger: discard()}
	n, err := w.RunOnce(ctx)
	if err != nil || n != 3 {
		t.Fatalf("muốn 3 dòng (deploy, writer_add hàm tạo, writer_add), được %d %v", n, err)
	}
	if _, err := reg.RemoveWriter(adminOpts, otherAddr); err != nil {
		t.Fatal(err)
	}
	s.backend.Commit()
	if n, err := w.RunOnce(ctx); err != nil || n != 1 {
		t.Fatalf("lượt sau chỉ đọc sự kiện mới: %d %v", n, err)
	}
	// Khởi động lại: con trỏ đọc lại từ khối của dòng mới nhất, khử trùng không sinh dòng mới.
	again := &AdminWatcher{Store: st, Chain: a, Logger: discard()}
	if n, err := again.RunOnce(ctx); err != nil || n != 0 {
		t.Fatalf("đọc lại không sinh dòng: %d %v", n, err)
	}
	if st.inserts != 4 {
		t.Fatalf("muốn 4 dòng, được %d", st.inserts)
	}
	codes := map[string]int{}
	for _, r := range st.audit {
		codes[r.ActionCode]++
		if r.Category != "config_change" || r.ActorKind != "system" || *r.TargetType != "anchor_contract" ||
			r.TargetID != nil || *r.TargetLabel != ledger.AddressHex(s.addr) || r.Result != "success" ||
			r.OccurredAt.IsZero() || r.LedgerRecordType != nil {
			t.Fatalf("dòng sai: %+v", r)
		}
		var d map[string]any
		if err := json.Unmarshal(r.Details, &d); err != nil {
			t.Fatal(err)
		}
		for _, k := range []string{"network", "chain_id", "contract_address", "tx_hash", "block_number", "log_index", "caller_address", "subject_address"} {
			if d[k] == nil {
				t.Fatalf("details thiếu %s: %s", k, r.Details)
			}
		}
		want := SourceEventID(s.chainID.String(), s.addr, common.HexToHash(d["tx_hash"].(string)), uint(d["log_index"].(float64)))
		if *r.SourceEventID != want {
			t.Fatal("source_event_id phải là UUIDv5 của chain:hợp đồng:tx:log_index")
		}
	}
	if codes["ledger.contract.deploy"] != 1 || codes["ledger.contract.writer_add"] != 2 || codes["ledger.contract.writer_remove"] != 1 {
		t.Fatalf("mã thao tác: %v", codes)
	}
}

func TestSourceEventIDIsDeterministicVersion5(t *testing.T) {
	addr := common.HexToAddress("0xAbCdEf0000000000000000000000000000000001")
	tx := common.HexToHash("0x01")
	a := SourceEventID("92612", addr, tx, 3)
	b := SourceEventID("92612", common.HexToAddress(strings.ToLower(addr.Hex())), tx, 3)
	if a != b {
		t.Fatal("cùng sự kiện phải cùng source_event_id bất kể chữ hoa thường của địa chỉ")
	}
	if u := uuid.MustParse(a); u.Version() != 5 {
		t.Fatalf("phải là UUID phiên bản 5, được %d", u.Version())
	}
	if a == SourceEventID("92612", addr, tx, 4) || a == SourceEventID("1", addr, tx, 3) {
		t.Fatal("khác log_index hoặc chain id phải khác source_event_id")
	}
}

// Đối chiếu ngược: lô trên hợp đồng không có dòng blockchain_anchor bị báo; có dòng rồi thì hết báo.
func TestReconcilerFindsOrphanBatches(t *testing.T) {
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
	r := &Reconciler{Store: st, Chain: a, Alerts: &fakeSink{}, Logger: discard()}
	orphans, err := r.RunOnce(ctx)
	if err != nil || len(orphans) != 1 || orphans[0].GroupID != foreign.GroupID || orphans[0].Seq != 1 {
		t.Fatalf("muốn một lô lạ seq 1, được %+v %v", orphans, err)
	}
	st.groups[foreign.GroupID] = true
	if orphans, err := r.RunOnce(ctx); err != nil || len(orphans) != 0 {
		t.Fatalf("đã có dòng thì hết báo: %+v %v", orphans, err)
	}
}

type fixedLock struct{ held bool }

func (l fixedLock) Hold(context.Context) (bool, error) { return l.held, nil }

// Bản sao không giữ khoá giám sát bỏ qua lượt; bản sao giữ khoá ghi nhật ký.
func TestMonitorRunsOnlyOnLockHolder(t *testing.T) {
	s := newSim(t)
	a := s.adapter(t, s.addr)
	ctx := ctxT(t)
	st := &fakeStore{}
	m := &Monitor{Watcher: &AdminWatcher{Store: st, Chain: a, Logger: discard()}, Lock: fixedLock{held: false}, Logger: discard()}
	m.watch(ctx)
	if st.inserts != 0 {
		t.Fatal("bản sao không giữ khoá không được ghi")
	}
	m.Lock = fixedLock{held: true}
	m.watch(ctx)
	if st.inserts != 2 {
		t.Fatalf("bản sao giữ khoá ghi deploy + writer_add, được %d", st.inserts)
	}
}
