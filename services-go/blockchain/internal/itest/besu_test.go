//go:build integration

package itest

import (
	"bufio"
	"context"
	"encoding/hex"
	"errors"
	"fmt"
	"math/big"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"testing"
	"time"

	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/ethclient"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Kiểm thử tích hợp với mạng thử Besu thật của task T5.2 (4 validator IBFT 2.0 + boot node). Chạy khi
// GDDD_ITEST_BESU=1 và mạng đã dựng ở gốc kho (make besu-keygen && make besu-up); thông tin mạng đọc từ
// infra/besu/generated/thong-tin-mang.env (không chứa khoá riêng; khoá đọc từ tệp mà nó trỏ tới).
// Kiểm: deploy hợp đồng, ghi kép lớp 1 primary + Besu secondary và đối chiếu khớp; tắt RPC Besu thì
// lô Besu nằm chờ, lớp 1 vẫn xác nhận và có mã xác minh, bật lại thì ghi tiếp; cutover chỉ đổi cấu hình.

// besuNet là mạng thử đã dựng cùng hợp đồng vừa deploy.
type besuNet struct {
	info     map[string]string
	client   *ethclient.Client
	chainID  *big.Int
	contract common.Address
}

func besuNetwork(t *testing.T) *besuNet {
	t.Helper()
	if os.Getenv("GDDD_ITEST_BESU") != "1" {
		t.Skip("cần GDDD_ITEST_BESU=1 và mạng thử Besu đã dựng (make besu-up)")
	}
	path := filepath.Join(repoRoot, "infra", "besu", "generated", "thong-tin-mang.env")
	f, err := os.Open(path)
	if err != nil {
		t.Fatalf("GDDD_ITEST_BESU=1 nhưng chưa có %s: %v", path, err)
	}
	defer func() { _ = f.Close() }()
	info := map[string]string{}
	sc := bufio.NewScanner(f)
	for sc.Scan() {
		line := strings.TrimSpace(sc.Text())
		if k, v, ok := strings.Cut(line, "="); ok && !strings.HasPrefix(line, "#") {
			info[k] = v
		}
	}
	id, err := strconv.ParseUint(info["BESU_CHAIN_ID"], 10, 64)
	if err != nil {
		t.Fatal(err)
	}
	client, err := ethclient.Dial(info["BESU_RPC_URL"])
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(client.Close)
	n := &besuNet{info: info, client: client, chainID: new(big.Int).SetUint64(id)}
	admin, err := ledger.LoadSignerKey(info["BESU_ADMIN_KEY_FILE"])
	if err != nil {
		t.Fatal(err)
	}
	raw, err := os.ReadFile(filepath.Join(repoRoot, "contracts", "solidity", "abi", "AnchorRegistry.bin-runtime"))
	if err != nil {
		t.Fatal(err)
	}
	runtime, err := hex.DecodeString(strings.TrimPrefix(strings.TrimSpace(string(raw)), "0x"))
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Minute)
	defer cancel()
	res, err := ledger.DeployAnchorRegistry(ctx, client, n.chainID, admin, common.HexToAddress(info["BESU_SIGNER_ADDRESS"]), runtime, nil)
	if err != nil {
		t.Fatalf("deploy AnchorRegistry: %v", err)
	}
	n.contract = res.Contract
	t.Logf("AnchorRegistry tại %s (khối %d)", res.Contract.Hex(), res.Block)
	return n
}

func (n *besuNet) adapter(t *testing.T) *ledger.BesuAdapter {
	t.Helper()
	key, err := ledger.LoadSignerKey(n.info["BESU_SIGNER_KEY_FILE"])
	if err != nil {
		t.Fatal(err)
	}
	a, err := ledger.NewBesuAdapter(ledger.BesuConfig{ChainID: n.chainID, Contract: n.contract, Confirmations: 1,
		ReceiptTimeout: 60 * time.Second, CallTimeout: 5 * time.Second,
		RPCRetry: []time.Duration{200 * time.Millisecond, 500 * time.Millisecond}}, n.client, key, discard())
	if err != nil {
		t.Fatal(err)
	}
	return a
}

// runID làm nhãn sự kiện khác nhau giữa các lần chạy: hợp đồng giữ mọi gốc đã ghi trên chuỗi, cùng
// gốc ghi lại cho lô khác là MerkleRootAlreadyAnchored.
var runID = strconv.FormatInt(time.Now().UnixNano(), 36)

func ingestLabels(t *testing.T, e *env, prefix string, n int) []string {
	t.Helper()
	ctx := context.Background()
	labels := make([]string, n)
	for i := range n {
		labels[i] = fmt.Sprintf("%s-%s-%02d", runID, prefix, i)
		if err := e.handler.Handle(ctx, event(labels[i], "case_decision", "case_step_change", "batch")); err != nil {
			t.Fatal(err)
		}
	}
	if got, err := e.worker.BuildOnce(ctx); err != nil || got != n {
		t.Fatalf("gom lô: %d %v", got, err)
	}
	return labels
}

type anchorRow struct {
	Role, Status, Cross string
	TxHash, ChainID     *string
	Block               *int64
	Retries             int
}

func anchorOf(t *testing.T, group string, network ledger.Network) anchorRow {
	t.Helper()
	var r anchorRow
	if err := adminPool.QueryRow(context.Background(), `SELECT anchor_role::text, status::text, cross_check_status::text,
		tx_hash, chain_id, block_number, retry_count FROM blockchain.blockchain_anchor WHERE anchor_group_id = $1 AND network = $2`,
		group, string(network)).Scan(&r.Role, &r.Status, &r.Cross, &r.TxHash, &r.ChainID, &r.Block, &r.Retries); err != nil {
		t.Fatal(err)
	}
	return r
}

func latestGroup(t *testing.T) string {
	t.Helper()
	var g string
	if err := adminPool.QueryRow(context.Background(), `SELECT anchor_group_id::text FROM blockchain.blockchain_anchor
		ORDER BY created_at DESC LIMIT 1`).Scan(&g); err != nil {
		t.Fatal(err)
	}
	return g
}

// onePrimaryPerGroup: mỗi lô logic đúng một dòng primary (uq_anchor_group_primary).
func onePrimaryPerGroup(t *testing.T) {
	t.Helper()
	if n := queryInt(t, `SELECT count(*) FROM (SELECT anchor_group_id FROM blockchain.blockchain_anchor
		GROUP BY anchor_group_id HAVING count(*) FILTER (WHERE anchor_role = 'primary') <> 1) x`); n != 0 {
		t.Fatalf("%d lô không có đúng một lớp primary", n)
	}
}

func docker(t *testing.T, args ...string) {
	t.Helper()
	if out, err := exec.Command("docker", args...).CombinedOutput(); err != nil {
		t.Fatalf("docker %v: %v\n%s", args, err, out)
	}
}

func TestBesuDualWriteOutageAndRecovery(t *testing.T) {
	n := besuNetwork(t)
	a := n.adapter(t)
	besu := ledger.NetworkBesu
	e := newEnvWith(t, ledger.NetworkLocalHashChain, &besu, a)
	ctx := context.Background()

	// 1. Ghi kép: lớp 1 primary, Besu secondary; hai lớp cùng merkle_root, đối chiếu khớp.
	labels := ingestLabels(t, e, "ghi-kep", 3)
	group := latestGroup(t)
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	if err := e.worker.CrossCheckOnce(ctx); err != nil {
		t.Fatal(err)
	}
	local, chainRow := anchorOf(t, group, ledger.NetworkLocalHashChain), anchorOf(t, group, ledger.NetworkBesu)
	if local.Role != "primary" || local.Status != "confirmed" || local.TxHash != nil || local.Block != nil {
		t.Fatalf("lớp 1 primary confirmed, không tx_hash: %+v", local)
	}
	if chainRow.Role != "secondary" || chainRow.Status != "confirmed" || chainRow.TxHash == nil || chainRow.Block == nil ||
		chainRow.ChainID == nil || *chainRow.ChainID != n.chainID.String() || chainRow.Cross != "matched" {
		t.Fatalf("Besu secondary confirmed, có tx_hash, số khối, chain id, đối chiếu matched: %+v", chainRow)
	}
	if n := queryInt(t, `SELECT count(DISTINCT merkle_root) FROM blockchain.blockchain_anchor WHERE anchor_group_id = $1`, group); n != 1 {
		t.Fatal("hai lớp phải cùng merkle_root")
	}
	onePrimaryPerGroup(t)
	// Biên nhận lưu trong CSDL đúng với chuỗi: giao dịch có thật, ở đúng khối.
	rcpt, err := n.client.TransactionReceipt(ctx, common.HexToHash(*chainRow.TxHash))
	if err != nil || rcpt.BlockNumber.Int64() != *chainRow.Block || rcpt.Status != 1 {
		t.Fatalf("biên nhận trên chuỗi: %+v %v", rcpt, err)
	}
	_ = labels

	// 2. Tắt RPC Besu (validator1): lô Besu nằm chờ, lớp 1 vẫn xác nhận và có mã xác minh.
	docker(t, "stop", "gddd-besu-validator1")
	restarted := false
	t.Cleanup(func() {
		if !restarted {
			_ = exec.Command("docker", "start", "gddd-besu-validator1").Run()
		}
	})
	down := ingestLabels(t, e, "mat-besu", 2)
	group2 := latestGroup(t)
	for range 2 {
		if err := stampSubmit(ctx, e); err != nil {
			t.Fatal(err)
		}
	}
	if a.Health(ctx) != ledger.HealthDown {
		t.Fatal("RPC tắt: Health phải down")
	}
	local2, chain2 := anchorOf(t, group2, ledger.NetworkLocalHashChain), anchorOf(t, group2, ledger.NetworkBesu)
	if local2.Status != "confirmed" {
		t.Fatalf("Besu ngừng không chặn lớp 1: %+v", local2)
	}
	if chain2.Status != "pending" || chain2.TxHash != nil || chain2.Block != nil || chain2.Retries == 0 || chain2.Cross != "pending" {
		t.Fatalf("Besu ngừng: lô nằm chờ pending, không mã giả: %+v", chain2)
	}
	sts, err := e.st.RecordStatuses(ctx, []store.RecordKey{{RecordType: ledger.RecordCaseStepChange, RecordID: uuidFor("record-" + down[0])}})
	if err != nil || len(sts) != 1 || sts[0].PrimaryStatus != ledger.StatusConfirmed || sts[0].VerificationCode == nil {
		t.Fatalf("primary lớp 1 confirmed, có mã xác minh thật: %+v %v", sts, err)
	}
	for _, v := range sts[0].Anchors {
		if v.Network == ledger.NetworkBesu && (v.Status != ledger.StatusPending || v.TxHash != nil) {
			t.Fatalf("tra cứu: lớp Besu hiển thị đang chờ ghi mốc, không tx_hash: %+v", v)
		}
	}
	if n := queryInt(t, `SELECT count(*) FROM blockchain.outbox_event WHERE event_name = 'audit.anchor_failed'`); n != 0 {
		t.Fatal("Besu không khả dụng không phải thất bại")
	}

	// 3. Bật lại: lô chờ được ghi, đối chiếu khớp.
	docker(t, "start", "gddd-besu-validator1")
	restarted = true
	deadline := time.Now().Add(5 * time.Minute)
	for a.Health(ctx) != ledger.HealthHealthy {
		if time.Now().After(deadline) {
			t.Fatal("RPC Besu không trở lại")
		}
		time.Sleep(2 * time.Second)
	}
	for time.Now().Before(deadline) {
		if err := stampSubmit(ctx, e); err != nil {
			t.Fatal(err)
		}
		if anchorOf(t, group2, ledger.NetworkBesu).Status == "confirmed" {
			break
		}
		time.Sleep(2 * time.Second)
	}
	if err := e.worker.CrossCheckOnce(ctx); err != nil {
		t.Fatal(err)
	}
	if r := anchorOf(t, group2, ledger.NetworkBesu); r.Status != "confirmed" || r.TxHash == nil || r.Cross != "matched" {
		t.Fatalf("bật lại: lô chờ phải được ghi và khớp: %+v", r)
	}
	onePrimaryPerGroup(t)
}

// Cutover Pha 2b: cùng mã, cùng lược đồ, chỉ đổi lớp primary trong cấu hình. Besu primary quyết định
// trạng thái và mã xác minh; lớp 1 thành archive, vẫn ghi.
func TestBesuCutoverIsConfigOnly(t *testing.T) {
	n := besuNetwork(t)
	a := n.adapter(t)
	e := newEnvWith(t, ledger.NetworkBesu, nil, a)
	ctx := context.Background()
	labels := ingestLabels(t, e, "cutover", 2)
	group := latestGroup(t)
	if err := stampSubmit(ctx, e); err != nil {
		t.Fatal(err)
	}
	chainRow, local := anchorOf(t, group, ledger.NetworkBesu), anchorOf(t, group, ledger.NetworkLocalHashChain)
	if chainRow.Role != "primary" || chainRow.Status != "confirmed" || chainRow.TxHash == nil || chainRow.Cross != "not_applicable" {
		t.Fatalf("Besu primary confirmed: %+v", chainRow)
	}
	if local.Role != "archive" || local.Status != "confirmed" {
		t.Fatalf("lớp 1 archive vẫn ghi: %+v", local)
	}
	onePrimaryPerGroup(t)
	sts, err := e.st.RecordStatuses(ctx, []store.RecordKey{{RecordType: ledger.RecordCaseStepChange, RecordID: uuidFor("record-" + labels[0])}})
	if err != nil || len(sts) != 1 || sts[0].PrimaryStatus != ledger.StatusConfirmed || sts[0].VerificationCode == nil {
		t.Fatalf("mã xác minh gán khi primary Besu confirmed: %+v %v", sts, err)
	}
	// Verify qua Adapter của lớp primary đọc lại getAnchor trên chuỗi.
	an, err := e.st.GroupPrimary(ctx, group)
	if err != nil {
		t.Fatal(err)
	}
	b, err := e.st.BatchOf(ctx, an)
	if err != nil {
		t.Fatal(err)
	}
	if err := a.Verify(ctx, b); err != nil {
		t.Fatalf("Verify trên chuỗi: %v", err)
	}
	// Revert từ Besu thật giải mã đúng custom error của hợp đồng: cùng gốc cho lô khác là sự cố toàn
	// vẹn; tài khoản không có quyền ghi là hợp đồng từ chối, không phải sự cố toàn vẹn.
	other := b
	other.GroupID = "00000000-0000-4000-8000-" + fmt.Sprintf("%012x", time.Now().UnixNano()&0xffffffffffff)
	other.TxHash, other.ChainID = nil, nil
	if _, err := a.Submit(ctx, other); !errors.Is(err, ledger.ErrIntegrity) || !strings.Contains(err.Error(), "MerkleRootAlreadyAnchored") {
		t.Fatalf("cùng gốc lô khác trên Besu: muốn ErrIntegrity MerkleRootAlreadyAnchored, được %v", err)
	}
	adminKey, err := ledger.LoadSignerKey(n.info["BESU_ADMIN_KEY_FILE"])
	if err != nil {
		t.Fatal(err)
	}
	stranger, err := ledger.NewBesuAdapter(ledger.BesuConfig{ChainID: n.chainID, Contract: n.contract, Confirmations: 1,
		ReceiptTimeout: 30 * time.Second, CallTimeout: 5 * time.Second}, n.client, adminKey, discard())
	if err != nil {
		t.Fatal(err)
	}
	fresh := b
	fresh.GroupID = "00000000-0000-4000-9000-" + fmt.Sprintf("%012x", time.Now().UnixNano()&0xffffffffffff)
	fresh.Leaves = fresh.Leaves[:1]
	fresh.MerkleRoot = fresh.Leaves[0].RecordHash
	fresh.TxHash, fresh.ChainID = nil, nil
	if _, err := stranger.Submit(ctx, fresh); !errors.Is(err, ledger.ErrRejected) || !strings.Contains(err.Error(), "NotWriter") {
		t.Fatalf("khoá quản trị không phải người ghi: muốn ErrRejected NotWriter, được %v", err)
	}
}
