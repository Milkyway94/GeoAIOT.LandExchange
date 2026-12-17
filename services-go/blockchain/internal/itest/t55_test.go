//go:build integration

package itest

import (
	"context"
	"crypto/sha256"
	"errors"
	"net"
	"net/http"
	"os/exec"
	"strings"
	"testing"
	"time"

	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/rpc"
	"github.com/google/uuid"

	"gddd-cantho/services-go/blockchain/internal/contractmon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/ledger/anchorregistry"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Task T5.5: khoá tư vấn chọn một bản sao chạy vòng gửi Besu, dòng audit_log ledger.contract.* trên
// PostgreSQL thật, và (GDDD_ITEST_BESU=1) kiểm hợp đồng, theo dõi sự kiện quản trị, đối chiếu ngược,
// validators_online với mạng thử Besu T5.2.

func openStore(t *testing.T) *store.Store {
	t.Helper()
	st, err := store.Open(context.Background(), svcURL, "")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(st.Close)
	return st
}

// Hai bản sao (hai pool, tài khoản svc_blockchain): chỉ một giữ khoá vòng gửi Besu; nhả thì bản kia lấy;
// kết nối giữ khoá bị cắt thì máy chủ nhả khoá và bản sao đó phát hiện, không tưởng mình còn giữ.
func TestSessionLockOneSenderAcrossReplicas(t *testing.T) {
	reset(t)
	ctx := context.Background()
	a, b := openStore(t).SessionLock(store.SendLockBesu), openStore(t).SessionLock(store.SendLockBesu)
	t.Cleanup(func() { a.Release(ctx); b.Release(ctx) })
	if ok, err := a.Hold(ctx); err != nil || !ok {
		t.Fatalf("bản sao A phải lấy được khoá: %v %v", ok, err)
	}
	if ok, err := a.Hold(ctx); err != nil || !ok {
		t.Fatal("A giữ khoá qua các lượt")
	}
	if ok, err := b.Hold(ctx); err != nil || ok {
		t.Fatalf("bản sao B không được lấy khoá khi A giữ: %v %v", ok, err)
	}
	a.Release(ctx)
	if ok, err := b.Hold(ctx); err != nil || !ok {
		t.Fatalf("A nhả thì B lấy: %v %v", ok, err)
	}
	// Cắt kết nối của B: máy chủ nhả khoá; A lấy được; B lượt sau biết mình không còn giữ.
	if _, err := adminPool.Exec(ctx, `SELECT pg_terminate_backend(pid) FROM pg_locks
		WHERE locktype = 'advisory' AND objid = $1 AND granted`, store.SendLockBesu); err != nil {
		t.Fatal(err)
	}
	deadline := time.Now().Add(10 * time.Second)
	for {
		ok, err := a.Hold(ctx)
		if err == nil && ok {
			break
		}
		if time.Now().After(deadline) {
			t.Fatalf("A không lấy lại được khoá sau khi kết nối của B bị cắt: %v", err)
		}
		time.Sleep(100 * time.Millisecond)
	}
	if ok, _ := b.Hold(ctx); ok {
		t.Fatal("B mất kết nối thì không còn giữ khoá")
	}
	// Khoá lớp 1 không tồn tại: vòng gửi local_hash_chain chạy ở mọi bản sao.
	if _, ok := store.SendLockKey(ledger.NetworkLocalHashChain); ok {
		t.Fatal("lớp 1 không có khoá vòng gửi")
	}
}

// Dòng ledger.contract.* ghi được vào audit_log thật (phân vùng theo occurred_at, CHECK actor_kind,
// target_id uuid để trống), ghi lại cùng sự kiện không sinh dòng thứ hai.
func TestContractAuditRowsOnPostgres(t *testing.T) {
	reset(t)
	ctx := context.Background()
	st := openStore(t)
	contract := common.HexToAddress("0x00000000000000000000000000000000000000c1")
	ev := ledger.AdminEvent{Kind: ledger.AdminWriterAdd, EventName: "WriterAdded", TxHash: common.HexToHash("0xabc"), LogIndex: 2,
		Block: 77, BlockTime: time.Now().UTC().Truncate(time.Second), Sender: common.HexToAddress("0x01"),
		Fields: map[string]common.Address{"writer": common.HexToAddress("0x02"), "by": common.HexToAddress("0x01")}}
	for range 2 {
		row, err := contractmon.AuditRow("92612", contract, ev)
		if err != nil {
			t.Fatal(err)
		}
		if _, err := st.RecordAudit(ctx, row, nil, nil); err != nil {
			t.Fatal(err)
		}
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE action_code = 'ledger.contract.writer_add'
		AND category = 'config_change' AND actor_kind = 'system' AND target_type = 'anchor_contract' AND target_id IS NULL
		AND target_label = $1 AND details->>'subject_address' = $2 AND source_event_id = $3`,
		ledger.AddressHex(contract), ledger.AddressHex(common.HexToAddress("0x02")),
		contractmon.SourceEventID("92612", contract, ev.TxHash, ev.LogIndex)); n != 1 {
		t.Fatalf("muốn đúng một dòng, được %d", n)
	}
	last, ok, err := st.LastContractEventBlock(ctx, "92612", ledger.AddressHex(contract))
	if err != nil || !ok || last != 77 {
		t.Fatalf("khối của dòng mới nhất: %d %v %v", last, ok, err)
	}
	if _, ok, _ := st.LastContractEventBlock(ctx, "1", ledger.AddressHex(contract)); ok {
		t.Fatal("chain id khác không có dòng")
	}
}

// opsRPC nối RPC vận hành của boot node mạng thử từ máy chạy test: boot node không mở cổng ra máy chủ và
// chỉ nhận Host gddd-besu-boot, nên quay số thẳng tới IP của container trên mạng gddd-besu-net.
func opsRPC(t *testing.T) *rpc.Client {
	t.Helper()
	out, err := exec.Command("docker", "inspect", "-f", "{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}", "gddd-besu-boot").Output()
	if err != nil {
		t.Fatalf("docker inspect gddd-besu-boot: %v", err)
	}
	ip := strings.TrimSpace(string(out))
	dialer := &net.Dialer{Timeout: 5 * time.Second}
	hc := &http.Client{Timeout: 10 * time.Second, Transport: &http.Transport{
		DialContext: func(ctx context.Context, network, _ string) (net.Conn, error) {
			return dialer.DialContext(ctx, network, net.JoinHostPort(ip, "8545"))
		}}}
	c, err := rpc.DialOptions(context.Background(), "http://gddd-besu-boot:8545", rpc.WithHTTPClient(hc))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(c.Close)
	return c
}

// Với mạng thử Besu thật: validators_online qua RPC vận hành của boot node; kiểm hợp đồng lúc khởi động
// (đổi địa chỉ hợp đồng trên môi trường đã có lô bị từ chối); sự kiện quản trị thành dòng audit_log, đọc
// lại không trùng; đối chiếu ngược phát hiện lô do tài khoản khác ghi.
func TestBesuContractOperations(t *testing.T) {
	n := besuNetwork(t)
	a := n.adapter(t)
	besu := ledger.NetworkBesu
	e := newEnvWith(t, ledger.NetworkLocalHashChain, &besu, a)
	ctx := context.Background()

	// validators_online theo besu_validators_online: 4 validator đều ký khối; boot node không tính.
	a.WithOperatorRPC(opsRPC(t))
	if online, err := a.ValidatorsOnline(ctx); err != nil || online != 4 {
		t.Fatalf("validators_online muốn 4, được %d %v", online, err)
	}

	// Một lô Besu đã xác nhận trong blockchain_anchor.
	ingestLabels(t, e, "t55", 2)
	group := latestGroup(t)
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	if r := anchorOf(t, group, ledger.NetworkBesu); r.Status != "confirmed" {
		t.Fatalf("lô Besu phải confirmed: %+v", r)
	}
	if err := (&contractmon.Guard{Store: e.st, Chain: a, Logger: discard()}).Check(ctx); err != nil {
		t.Fatalf("hợp đồng đúng: %v", err)
	}
	// Đổi GDDD_BESU_CONTRACT_ADDRESS sang hợp đồng mới deploy: từ chối khởi động.
	other := besuNetwork(t)
	moved := other.adapter(t)
	if err := (&contractmon.Guard{Store: e.st, Chain: moved, Logger: discard()}).Check(ctx); !errors.Is(err, contractmon.ErrContractMismatch) {
		t.Fatalf("hợp đồng khác trên môi trường đã có lô: muốn ErrContractMismatch, được %v", err)
	}

	// Sự kiện quản trị: deploy + writer_add của hàm tạo, rồi addWriter/removeWriter bằng khoá quản trị.
	adminKey, err := ledger.LoadSignerKey(n.info["BESU_ADMIN_KEY_FILE"])
	if err != nil {
		t.Fatal(err)
	}
	reg, err := anchorregistry.NewAnchorRegistry(n.contract, n.client)
	if err != nil {
		t.Fatal(err)
	}
	opts, err := bind.NewKeyedTransactorWithChainID(adminKey, n.chainID)
	if err != nil {
		t.Fatal(err)
	}
	extra := common.HexToAddress("0x00000000000000000000000000000000000000e5")
	for _, call := range []func() error{
		func() error { tx, err := reg.AddWriter(opts, extra); return waitTx(ctx, n, tx, err) },
		func() error { tx, err := reg.RemoveWriter(opts, extra); return waitTx(ctx, n, tx, err) },
	} {
		if err := call(); err != nil {
			t.Fatal(err)
		}
	}
	w := &contractmon.AdminWatcher{Store: e.st, Chain: a, Logger: discard()}
	written, err := w.RunOnce(ctx)
	if err != nil || written != 4 {
		t.Fatalf("muốn 4 dòng (deploy, writer_add hàm tạo, writer_add, writer_remove), được %d %v", written, err)
	}
	again := &contractmon.AdminWatcher{Store: e.st, Chain: a, Logger: discard()}
	if written, err := again.RunOnce(ctx); err != nil || written != 0 {
		t.Fatalf("khởi động lại đọc lại không sinh dòng: %d %v", written, err)
	}
	contract := ledger.AddressHex(n.contract)
	if c := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE details->>'contract_address' = $1`, contract); c != 4 {
		t.Fatalf("muốn 4 dòng cho hợp đồng, được %d", c)
	}
	if c := queryInt(t, `SELECT count(*) FROM blockchain.audit_log WHERE details->>'contract_address' = $1
		AND action_code = 'ledger.contract.deploy' AND details->>'subject_address' = $2 AND details->>'caller_address' = $2`,
		contract, strings.ToLower(n.info["BESU_ADMIN_ADDRESS"])); c != 1 {
		t.Fatalf("dòng deploy: quản trị là khoá quan-tri, được %d", c)
	}

	// Đối chiếu ngược: lô của sàn có dòng; lô ghi thẳng lên hợp đồng (không qua sàn) bị báo.
	r := &contractmon.Reconciler{Store: e.st, Chain: a, Alerts: e.st, Logger: discard()}
	if orphans, err := r.RunOnce(ctx); err != nil || len(orphans) != 0 {
		t.Fatalf("mọi lô của sàn có dòng blockchain_anchor: %+v %v", orphans, err)
	}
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
	h := sha256.Sum256([]byte("lo-la-" + foreign.GroupID))
	foreign.Leaves = []ledger.Leaf{{Seq: 1, RecordType: ledger.RecordCaseStepChange, RecordID: uuid.NewString(), RecordHash: h[:]}}
	foreign.MerkleRoot = h[:]
	foreign.TxHash, foreign.ChainID = nil, nil
	if _, err := a.Submit(ctx, foreign); err != nil {
		t.Fatal(err)
	}
	orphans, err := r.RunOnce(ctx)
	if err != nil || len(orphans) != 1 || orphans[0].GroupID != foreign.GroupID {
		t.Fatalf("lô lạ trên hợp đồng phải bị báo: %+v %v", orphans, err)
	}
	if a.Health(ctx) != ledger.HealthHealthy {
		t.Fatal("mạng chạy: Health healthy")
	}
}

// waitTx chờ giao dịch quản trị vào khối.
func waitTx(ctx context.Context, n *besuNet, tx interface{ Hash() common.Hash }, err error) error {
	if err != nil {
		return err
	}
	deadline := time.Now().Add(time.Minute)
	for time.Now().Before(deadline) {
		r, err := n.client.TransactionReceipt(ctx, tx.Hash())
		if err == nil && r != nil {
			if r.Status != 1 {
				return errors.New("giao dịch quản trị bị revert")
			}
			return nil
		}
		time.Sleep(time.Second)
	}
	return errors.New("hết hạn chờ giao dịch quản trị")
}

// besu_validators_online trên mạng thử thật: tắt validator4 thì còn 3 trực tuyến sau một cửa sổ 2 × 4 khối;
// tắt thêm validator3 thì mạng đứng: validators_online null (ErrStalled), Health down. Bật lại cả hai và chờ
// mạng ghi khối lại (khôi phục IBFT không tức thì, docs/runbooks/khoa-ghi-moc.md mục 5).
func TestBesuValidatorsOnlineDrill(t *testing.T) {
	n := besuNetwork(t)
	key, err := ledger.LoadSignerKey(n.info["BESU_SIGNER_KEY_FILE"])
	if err != nil {
		t.Fatal(err)
	}
	a, err := ledger.NewBesuAdapter(ledger.BesuConfig{ChainID: n.chainID, Contract: n.contract, Confirmations: 1,
		ReceiptTimeout: 30 * time.Second, CallTimeout: 5 * time.Second, RPCRetry: []time.Duration{200 * time.Millisecond},
		BlockPeriod: 5 * time.Second}, n.client, key, discard())
	if err != nil {
		t.Fatal(err)
	}
	a.WithOperatorRPC(opsRPC(t))
	ctx := context.Background()
	stopped := []string{}
	t.Cleanup(func() {
		for _, c := range stopped {
			_ = exec.Command("docker", "start", c).Run()
		}
	})
	stop := func(c string) { docker(t, "stop", c); stopped = append(stopped, c) }
	until := func(what string, limit time.Duration, ok func() bool) {
		t.Helper()
		deadline := time.Now().Add(limit)
		for !ok() {
			if time.Now().After(deadline) {
				t.Fatalf("hết hạn chờ: %s", what)
			}
			time.Sleep(2 * time.Second)
		}
	}

	stop("gddd-besu-validator4")
	until("còn 3 validator trực tuyến", 2*time.Minute, func() bool { v, err := a.ValidatorsOnline(ctx); return err == nil && v == 3 })
	if a.Health(ctx) != ledger.HealthHealthy {
		t.Fatal("3/4 validator: mạng vẫn ghi khối, healthy")
	}
	stop("gddd-besu-validator3")
	until("mạng đứng: validators_online null", 2*time.Minute, func() bool {
		_, err := a.ValidatorsOnline(ctx)
		return errors.Is(err, ledger.ErrStalled)
	})
	if h := a.Health(ctx); h != ledger.HealthDown {
		t.Fatalf("mạng đứng: muốn down, được %s", h)
	}
	docker(t, "start", "gddd-besu-validator3")
	docker(t, "start", "gddd-besu-validator4")
	stopped = nil
	until("mạng ghi khối lại", 10*time.Minute, func() bool { return a.Health(ctx) == ledger.HealthHealthy })
	until("bốn validator ký khối lại", 5*time.Minute, func() bool { v, err := a.ValidatorsOnline(ctx); return err == nil && v == 4 })
}
