package ledger

import (
	"context"
	"crypto/ecdsa"
	"crypto/sha256"
	"errors"
	"fmt"
	"math/big"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	ethereum "github.com/ethereum/go-ethereum"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/core/types"
	"github.com/ethereum/go-ethereum/crypto"
	"github.com/ethereum/go-ethereum/ethclient/simulated"
	"github.com/google/uuid"

	"gddd-cantho/services-go/blockchain/internal/merkle"
)

// simChain là backend simulated của go-ethereum (chain id 1337) với hợp đồng AnchorRegistry đã deploy.
type simChain struct {
	sim      *simulated.Backend
	client   simulated.Client
	admin    *ecdsa.PrivateKey
	writer   *ecdsa.PrivateKey
	stranger *ecdsa.PrivateKey
	contract common.Address
	chainID  *big.Int
}

func newSimChain(t *testing.T) *simChain {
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
	sim := simulated.NewBackend(alloc)
	t.Cleanup(func() { _ = sim.Close() })
	c := &simChain{sim: sim, client: sim.Client(), admin: keys[0], writer: keys[1], stranger: keys[2]}
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	id, err := c.client.ChainID(ctx)
	if err != nil {
		t.Fatal(err)
	}
	c.chainID = id
	res, err := DeployAnchorRegistry(ctx, c.client, id, c.admin, crypto.PubkeyToAddress(c.writer.PublicKey), nil,
		func() { sim.Commit() })
	if err != nil {
		t.Fatal(err)
	}
	c.contract = res.Contract
	return c
}

// mine đào khối định kỳ đến khi test kết thúc (simulated chỉ đào khi Commit).
func (c *simChain) mine(t *testing.T) {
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
				c.sim.Commit()
			}
		}
	}()
	t.Cleanup(func() { cancel(); wg.Wait() })
}

func (c *simChain) adapter(t *testing.T, backend EVMBackend, key *ecdsa.PrivateKey, mod func(*BesuConfig)) *BesuAdapter {
	t.Helper()
	cfg := BesuConfig{ChainID: c.chainID, Contract: c.contract, Confirmations: 1, ReceiptTimeout: 5 * time.Second,
		CallTimeout: 2 * time.Second, RPCRetry: []time.Duration{time.Millisecond, time.Millisecond}, PollInterval: 10 * time.Millisecond}
	if mod != nil {
		mod(&cfg)
	}
	if backend == nil {
		backend = c.client
	}
	a, err := NewBesuAdapter(cfg, backend, key, nil)
	if err != nil {
		t.Fatal(err)
	}
	return a
}

// batchOf dựng lô n bản ghi với mã băm sinh từ nhãn.
func batchOf(t *testing.T, label string, n int) Batch {
	t.Helper()
	b := Batch{AnchorID: uuid.NewString(), GroupID: uuid.NewString(), Mode: ModeBatch}
	hashes := make([][]byte, n)
	for i := range n {
		h := sha256.Sum256([]byte(fmt.Sprintf("%s-%d", label, i)))
		hashes[i] = h[:]
		b.Leaves = append(b.Leaves, Leaf{Seq: int64(i + 1), RecordType: RecordCaseStepChange, RecordID: uuid.NewString(), RecordHash: h[:]})
	}
	root, err := merkle.Root(hashes)
	if err != nil {
		t.Fatal(err)
	}
	b.MerkleRoot = root
	return b
}

func ctxT(t *testing.T) context.Context {
	t.Helper()
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	t.Cleanup(cancel)
	return ctx
}

func TestBesuSubmitConfirmsAndVerifies(t *testing.T) {
	c := newSimChain(t)
	c.mine(t)
	a := c.adapter(t, nil, c.writer, nil)
	ctx := ctxT(t)
	if h := a.Health(ctx); h != HealthHealthy {
		t.Fatalf("Health = %s", h)
	}
	b := batchOf(t, "ghi", 5)
	rc, err := a.Submit(ctx, b)
	if err != nil {
		t.Fatal(err)
	}
	if rc.Status != StatusConfirmed || rc.TxHash == nil || rc.BlockNumber == nil || rc.ChainID == nil || *rc.ChainID != c.chainID.String() {
		t.Fatalf("biên nhận thiếu: %+v", rc)
	}
	if err := a.Verify(ctx, b); err != nil {
		t.Fatalf("Verify: %v", err)
	}
	// Gửi lại cùng lô (mất biên nhận): không gửi giao dịch mới, trả đúng tx_hash và số khối đã ghi.
	nonceBefore, _ := c.client.NonceAt(ctx, a.Signer(), nil)
	rc2, err := a.Submit(ctx, b)
	if err != nil || rc2.Status != StatusConfirmed || *rc2.TxHash != *rc.TxHash || *rc2.BlockNumber != *rc.BlockNumber {
		t.Fatalf("gửi lại: %+v %v", rc2, err)
	}
	if n, _ := c.client.NonceAt(ctx, a.Signer(), nil); n != nonceBefore {
		t.Fatalf("gửi lại không được tạo giao dịch mới: nonce %d -> %d", nonceBefore, n)
	}
}

func TestBesuAlreadyRecordedRevertTreatedAsRecorded(t *testing.T) {
	c := newSimChain(t)
	c.mine(t)
	a := c.adapter(t, nil, c.writer, nil)
	ctx := ctxT(t)
	b := batchOf(t, "trung", 3)
	if _, err := a.Submit(ctx, b); err != nil {
		t.Fatal(err)
	}
	in, err := inputOf(b)
	if err != nil {
		t.Fatal(err)
	}
	// Giả lập bản sao khác đã ghi giữa lúc đọc và lúc gửi: gửi thẳng, hợp đồng revert AnchorAlreadyRecorded.
	if _, err := a.send(ctx, in); !errors.Is(err, errAlreadyRecorded) {
		t.Fatalf("muốn AnchorAlreadyRecorded, được %v", err)
	}
}

func TestBesuConflictsAreIntegrityErrors(t *testing.T) {
	c := newSimChain(t)
	c.mine(t)
	a := c.adapter(t, nil, c.writer, nil)
	ctx := ctxT(t)
	b := batchOf(t, "goc", 4)
	if _, err := a.Submit(ctx, b); err != nil {
		t.Fatal(err)
	}
	// Cùng lô, gốc khác (AnchorConflict): phát hiện ngay ở bước đọc, không gửi giao dịch.
	other := batchOf(t, "khac", 4)
	other.GroupID = b.GroupID
	if _, err := a.Submit(ctx, other); !errors.Is(err, ErrIntegrity) {
		t.Fatalf("cùng lô khác gốc: muốn ErrIntegrity, được %v", err)
	}
	in, _ := inputOf(other)
	if _, err := a.send(ctx, in); !errors.Is(err, ErrIntegrity) || !strings.Contains(err.Error(), "AnchorConflict") {
		t.Fatalf("revert AnchorConflict: muốn ErrIntegrity, được %v", err)
	}
	// Cùng gốc, lô khác (MerkleRootAlreadyAnchored).
	same := b
	same.GroupID = uuid.NewString()
	if _, err := a.Submit(ctx, same); !errors.Is(err, ErrIntegrity) || !strings.Contains(err.Error(), "MerkleRootAlreadyAnchored") {
		t.Fatalf("cùng gốc lô khác: muốn ErrIntegrity, được %v", err)
	}
	// Verify: lô chưa ghi và lô có gốc tại chỗ bị sửa đều là sai lệch toàn vẹn.
	if err := a.Verify(ctx, batchOf(t, "chua-ghi", 2)); !errors.Is(err, ErrIntegrity) {
		t.Fatalf("Verify lô chưa ghi: %v", err)
	}
	if err := a.Verify(ctx, other); !errors.Is(err, ErrIntegrity) {
		t.Fatalf("Verify lô lệch: %v", err)
	}
}

func TestBesuRejectsBadBatchBeforeSending(t *testing.T) {
	c := newSimChain(t)
	a := c.adapter(t, nil, c.writer, nil)
	b := batchOf(t, "sai", 3)
	b.MerkleRoot = append([]byte(nil), b.MerkleRoot...)
	b.MerkleRoot[0] ^= 1
	if _, err := a.Submit(ctxT(t), b); !errors.Is(err, ErrIntegrity) {
		t.Fatalf("gốc không dựng đúng từ lá: muốn ErrIntegrity, được %v", err)
	}
}

func TestBesuNotWriterIsRejectedNotRetried(t *testing.T) {
	c := newSimChain(t)
	f := &faultyBackend{EVMBackend: c.client}
	a := c.adapter(t, f, c.stranger, nil)
	_, err := a.Submit(ctxT(t), batchOf(t, "khong-quyen", 2))
	if !errors.Is(err, ErrRejected) || !strings.Contains(err.Error(), "NotWriter") {
		t.Fatalf("muốn ErrRejected NotWriter, được %v", err)
	}
	if errors.Is(err, ErrIntegrity) {
		t.Fatal("từ chối quyền không phải sự cố toàn vẹn")
	}
	if n := f.estimates.Load(); n != 1 {
		t.Fatalf("revert không được thử lại: %d lần ước lượng", n)
	}
}

func TestBesuNetworkErrorsRetryThenQueue(t *testing.T) {
	c := newSimChain(t)
	c.mine(t)
	ctx := ctxT(t)
	// Lỗi mạng ít hơn số lần thử: vẫn ghi được trong cùng lần gửi.
	f := &faultyBackend{EVMBackend: c.client}
	f.fail.Store(2)
	a := c.adapter(t, f, c.writer, nil)
	if rc, err := a.Submit(ctx, batchOf(t, "mang-chap-chon", 2)); err != nil || rc.Status != StatusConfirmed {
		t.Fatalf("lỗi mạng tạm thời: %+v %v", rc, err)
	}
	// Mạng mất hẳn: lỗi tạm thời (lô nằm chờ ở hàng đợi), không phải failed, không biên nhận giả.
	f.fail.Store(1 << 20)
	rc, err := a.Submit(ctx, batchOf(t, "mat-mang", 2))
	if err == nil || errors.Is(err, ErrIntegrity) || errors.Is(err, ErrRejected) || rc.TxHash != nil || rc.Status != "" {
		t.Fatalf("mất mạng: muốn lỗi tạm thời không biên nhận, được %+v %v", rc, err)
	}
	if h := a.Health(ctx); h != HealthDown {
		t.Fatalf("Health khi mất mạng = %s", h)
	}
	if err := a.Verify(ctx, batchOf(t, "mat-mang", 2)); err == nil || errors.Is(err, ErrIntegrity) {
		t.Fatalf("Verify khi mất mạng phải là lỗi tạm thời: %v", err)
	}
}

func TestBesuWrongChainWaits(t *testing.T) {
	c := newSimChain(t)
	a := c.adapter(t, nil, c.writer, func(cfg *BesuConfig) { cfg.ChainID = big.NewInt(92612) })
	_, err := a.Submit(ctxT(t), batchOf(t, "sai-mang", 2))
	if err == nil || errors.Is(err, ErrIntegrity) || errors.Is(err, ErrRejected) {
		t.Fatalf("sai chain id: muốn lỗi tạm thời, được %v", err)
	}
	if a.Health(ctxT(t)) != HealthDown {
		t.Fatal("sai chain id: Health phải down")
	}
}

func TestBesuPendingTxIsFollowedNotResent(t *testing.T) {
	c := newSimChain(t)
	ctx := ctxT(t)
	a := c.adapter(t, nil, c.writer, func(cfg *BesuConfig) {
		cfg.ReceiptTimeout = 100 * time.Millisecond
		cfg.Confirmations = 3
	})
	b := batchOf(t, "cho-khoi", 2)
	rc, err := a.Submit(ctx, b) // không đào khối: hết hạn chờ, lô ở submitted kèm tx_hash
	if err != nil || rc.Status != StatusSubmitted || rc.TxHash == nil || rc.BlockNumber != nil {
		t.Fatalf("chưa vào khối: %+v %v", rc, err)
	}
	b.TxHash = rc.TxHash
	rc2, err := a.Submit(ctx, b) // giao dịch còn trong pool: chờ tiếp, không gửi giao dịch thứ hai
	if err != nil || rc2.Status != StatusSubmitted || *rc2.TxHash != *rc.TxHash {
		t.Fatalf("còn trong pool: %+v %v", rc2, err)
	}
	c.sim.Commit() // vào khối nhưng chưa đủ 3 khối
	rc3, err := a.Submit(ctx, b)
	if err != nil || rc3.Status != StatusSubmitted || *rc3.TxHash != *rc.TxHash {
		t.Fatalf("chưa đủ độ sâu: %+v %v", rc3, err)
	}
	c.sim.Commit()
	c.sim.Commit()
	rc4, err := a.Submit(ctx, b)
	if err != nil || rc4.Status != StatusConfirmed || *rc4.TxHash != *rc.TxHash || rc4.BlockNumber == nil {
		t.Fatalf("đủ độ sâu: %+v %v", rc4, err)
	}
	if n, _ := c.client.NonceAt(ctx, a.Signer(), nil); n != 1 {
		t.Fatalf("chỉ một giao dịch được gửi, nonce = %d", n)
	}
}

func TestBesuConcurrentSubmitsShareNonceSafely(t *testing.T) {
	c := newSimChain(t)
	c.mine(t)
	a := c.adapter(t, nil, c.writer, nil)
	ctx := ctxT(t)
	const n = 8
	var wg sync.WaitGroup
	errs := make(chan error, n)
	for i := range n {
		wg.Add(1)
		go func() {
			defer wg.Done()
			b := batchOf(t, fmt.Sprintf("dong-thoi-%d", i), i+1)
			rc, err := a.Submit(ctx, b)
			if err == nil && rc.Status != StatusConfirmed {
				err = fmt.Errorf("lô %d: %s", i, rc.Status)
			}
			errs <- err
		}()
	}
	wg.Wait()
	close(errs)
	for err := range errs {
		if err != nil {
			t.Fatal(err)
		}
	}
	if got, _ := c.client.NonceAt(ctx, a.Signer(), nil); got != n {
		t.Fatalf("muốn %d giao dịch, nonce = %d", n, got)
	}
}

func TestLoadSignerKeyNeverLeaksContent(t *testing.T) {
	dir := t.TempDir()
	k, _ := crypto.GenerateKey()
	good := filepath.Join(dir, "key")
	if err := os.WriteFile(good, []byte("0x"+common.Bytes2Hex(crypto.FromECDSA(k))+"\n"), 0o600); err != nil {
		t.Fatal(err)
	}
	got, err := LoadSignerKey(good)
	if err != nil || crypto.PubkeyToAddress(got.PublicKey) != crypto.PubkeyToAddress(k.PublicKey) {
		t.Fatalf("đọc khoá: %v", err)
	}
	if KeyFileTooOpen(good) {
		t.Fatal("quyền 600 không bị coi là mở")
	}
	bad := filepath.Join(dir, "bad")
	secret := "khong-phai-khoa-bi-mat-zzzz"
	if err := os.WriteFile(bad, []byte(secret), 0o644); err != nil { //nolint:gosec // tệp thử quyền mở
		t.Fatal(err)
	}
	_, err = LoadSignerKey(bad)
	if err == nil || strings.Contains(err.Error(), secret) || strings.Contains(err.Error(), "zzzz") {
		t.Fatalf("lỗi không được chứa nội dung tệp: %v", err)
	}
	if !KeyFileTooOpen(bad) {
		t.Fatal("quyền 644 phải bị coi là mở")
	}
}

func TestDecodeRevertIgnoresTransportErrors(t *testing.T) {
	if _, ok := decodeRevert(errors.New("dial tcp 127.0.0.1:28545: connect: connection refused")); ok {
		t.Fatal("lỗi mạng không phải revert")
	}
}

// faultyBackend làm lỗi mạng `fail` lời gọi đầu tiên và đếm số lần ước lượng gas.
type faultyBackend struct {
	EVMBackend
	fail      atomic.Int64
	estimates atomic.Int64
}

var errConnRefused = errors.New("dial tcp 127.0.0.1:28545: connect: connection refused")

func (f *faultyBackend) down() bool { return f.fail.Add(-1) >= 0 }

func (f *faultyBackend) ChainID(ctx context.Context) (*big.Int, error) {
	if f.down() {
		return nil, errConnRefused
	}
	return f.EVMBackend.ChainID(ctx)
}

func (f *faultyBackend) CallContract(ctx context.Context, msg ethereum.CallMsg, block *big.Int) ([]byte, error) {
	if f.down() {
		return nil, errConnRefused
	}
	return f.EVMBackend.CallContract(ctx, msg, block)
}

func (f *faultyBackend) EstimateGas(ctx context.Context, msg ethereum.CallMsg) (uint64, error) {
	f.estimates.Add(1)
	return f.EVMBackend.EstimateGas(ctx, msg)
}
