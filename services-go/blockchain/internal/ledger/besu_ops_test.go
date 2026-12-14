package ledger

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"testing"
	"time"

	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/crypto"

	"gddd-cantho/services-go/blockchain/internal/ledger/anchorregistry"
)

// fakeOps trả lời JSON-RPC vận hành của boot node theo dữ liệu dựng sẵn (định dạng của Besu: số hex).
type fakeOps struct {
	head       uint64
	ts         time.Time
	validators []common.Address
	proposed   map[common.Address]uint64
	gotRange   [2]string
	err        error
}

func (f *fakeOps) CallContext(_ context.Context, result any, method string, args ...any) error {
	if f.err != nil {
		return f.err
	}
	var v any
	switch method {
	case "eth_getBlockByNumber":
		v = map[string]string{"number": fmt.Sprintf("0x%x", f.head), "timestamp": fmt.Sprintf("0x%x", f.ts.Unix())}
	case "ibft_getValidatorsByBlockNumber":
		v = f.validators
	case "ibft_getSignerMetrics":
		f.gotRange = [2]string{args[0].(string), args[1].(string)}
		out := []map[string]string{}
		for a, n := range f.proposed {
			out = append(out, map[string]string{"address": a.Hex(), "proposedBlockCount": fmt.Sprintf("0x%x", n),
				"lastProposedBlockNumber": "0x1"})
		}
		v = out
	default:
		return fmt.Errorf("phương thức lạ %s", method)
	}
	raw, err := json.Marshal(v)
	if err != nil {
		return err
	}
	return json.Unmarshal(raw, result)
}

// validatorSet trả n địa chỉ khác nhau.
func validatorSet(n int) []common.Address {
	out := make([]common.Address, n)
	for i := range out {
		out[i] = common.BytesToAddress([]byte{0xaa, byte(i + 1)})
	}
	return out
}

func opsAdapter(t *testing.T, ops *fakeOps, now time.Time) *BesuAdapter {
	t.Helper()
	c := newSimChain(t)
	a := c.adapter(t, nil, c.writer, func(cfg *BesuConfig) { cfg.BlockPeriod = 5 * time.Second })
	a.now = func() time.Time { return now }
	if ops != nil {
		a.WithOperatorRPC(ops)
	}
	return a
}

// besu_validators_online (docs/05 mục 5.19, QT-AL7): trực tuyến là đã đề xuất ≥ 1 khối trong 2 × số validator
// khối gần nhất; validator không đề xuất khối nào và địa chỉ ngoài danh sách validator (boot node) không tính.
func TestValidatorsOnlineCountsProposersInWindow(t *testing.T) {
	now := time.Unix(1_800_000_000, 0)
	v := validatorSet(4)
	ops := &fakeOps{head: 100, ts: now.Add(-4 * time.Second), validators: v,
		proposed: map[common.Address]uint64{v[0]: 3, v[1]: 2, v[2]: 0, common.BytesToAddress([]byte{0xbb}): 5}}
	a := opsAdapter(t, ops, now)
	n, err := a.ValidatorsOnline(ctxT(t))
	if err != nil || n != 2 {
		t.Fatalf("muốn 2 validator trực tuyến, được %d %v", n, err)
	}
	if ops.gotRange != [2]string{"0x5d", "0x64"} { // 8 khối: 93..100
		t.Fatalf("cửa sổ phải là 2 × 4 khối gần nhất, được %v", ops.gotRange)
	}
}

// Mạng đứng (khối mới nhất cũ hơn 3 × chu kỳ khối): không suy được số validator, null và Health down.
func TestValidatorsOnlineStalledNetwork(t *testing.T) {
	now := time.Unix(1_800_000_000, 0)
	v := validatorSet(4)
	ops := &fakeOps{head: 100, ts: now.Add(-16 * time.Second), validators: v, proposed: map[common.Address]uint64{v[0]: 8}}
	a := opsAdapter(t, ops, now)
	if _, err := a.ValidatorsOnline(ctxT(t)); !errors.Is(err, ErrStalled) {
		t.Fatalf("muốn ErrStalled, được %v", err)
	}
}

func TestValidatorsOnlineWithoutOperatorRPCIsNull(t *testing.T) {
	a := opsAdapter(t, nil, time.Now())
	if _, err := a.ValidatorsOnline(ctxT(t)); !errors.Is(err, ErrNoOperatorRPC) {
		t.Fatalf("muốn ErrNoOperatorRPC, được %v", err)
	}
	if _, err := (&BesuAdapter{}).ValidatorsOnline(ctxT(t)); !errors.Is(err, ErrNotConfigured) {
		t.Fatalf("chưa cấu hình: muốn ErrNotConfigured, được %v", err)
	}
	ops := &fakeOps{err: errors.New("mất kết nối")}
	a.WithOperatorRPC(ops)
	if _, err := a.ValidatorsOnline(ctxT(t)); err == nil {
		t.Fatal("RPC vận hành lỗi phải trả lỗi (null), không trả số")
	}
}

// Health down khi khối mới nhất trên RPC ghi mốc quá cũ (mạng đứng), healthy khi khối còn mới.
func TestHealthDownWhenHeadStale(t *testing.T) {
	c := newSimChain(t)
	a := c.adapter(t, nil, c.writer, func(cfg *BesuConfig) { cfg.BlockPeriod = 5 * time.Second })
	ctx := ctxT(t)
	h, err := c.client.HeaderByNumber(ctx, nil)
	if err != nil {
		t.Fatal(err)
	}
	head := time.Unix(int64(h.Time), 0)
	a.now = func() time.Time { return head.Add(10 * time.Second) }
	if got := a.Health(ctx); got != HealthHealthy {
		t.Fatalf("khối 10 giây trước: muốn healthy, được %s", got)
	}
	a.now = func() time.Time { return head.Add(16 * time.Second) }
	if got := a.Health(ctx); got != HealthDown {
		t.Fatalf("khối 16 giây trước (quá 3 × 5 giây): muốn down, được %s", got)
	}
}

// Đọc sự kiện quản trị trên backend simulated: deploy (AdminTransferred của hàm tạo), thêm, bớt người ghi,
// đề cử và nhận quyền quản trị; người gọi là tài khoản gửi giao dịch.
func TestAdminEventsDecodeAllKinds(t *testing.T) {
	c := newSimChain(t)
	ctx := ctxT(t)
	reg, err := anchorregistry.NewAnchorRegistry(c.contract, c.client)
	if err != nil {
		t.Fatal(err)
	}
	adminOpts, err := bind.NewKeyedTransactorWithChainID(c.admin, c.chainID)
	if err != nil {
		t.Fatal(err)
	}
	strangerOpts, err := bind.NewKeyedTransactorWithChainID(c.stranger, c.chainID)
	if err != nil {
		t.Fatal(err)
	}
	stranger := crypto.PubkeyToAddress(c.stranger.PublicKey)
	writer := crypto.PubkeyToAddress(c.writer.PublicKey)
	admin := crypto.PubkeyToAddress(c.admin.PublicKey)
	steps := []func() error{
		func() error { _, err := reg.AddWriter(adminOpts, stranger); return err },
		func() error { _, err := reg.RemoveWriter(adminOpts, stranger); return err },
		func() error { _, err := reg.TransferAdmin(adminOpts, stranger); return err },
		func() error { _, err := reg.AcceptAdmin(strangerOpts); return err },
	}
	for _, s := range steps {
		if err := s(); err != nil {
			t.Fatal(err)
		}
		c.sim.Commit()
	}
	a := c.adapter(t, nil, c.writer, nil)
	head, err := a.SafeHead(ctx)
	if err != nil {
		t.Fatal(err)
	}
	evs, err := a.AdminEvents(ctx, 0, head)
	if err != nil {
		t.Fatal(err)
	}
	want := []struct {
		kind    AdminEventKind
		sender  common.Address
		field   string
		subject common.Address
	}{
		{AdminDeploy, admin, "new_admin", admin},
		{AdminWriterAdd, admin, "writer", writer},
		{AdminWriterAdd, admin, "writer", stranger},
		{AdminWriterRemove, admin, "writer", stranger},
		{AdminTransferStart, admin, "pending_admin", stranger},
		{AdminTransferDone, stranger, "new_admin", stranger},
	}
	if len(evs) != len(want) {
		t.Fatalf("muốn %d sự kiện, được %d: %+v", len(want), len(evs), evs)
	}
	for i, w := range want {
		e := evs[i]
		if e.Kind != w.kind || e.Sender != w.sender || e.Fields[w.field] != w.subject || e.BlockTime.IsZero() || e.TxHash == (common.Hash{}) {
			t.Fatalf("sự kiện %d: muốn %+v, được %+v", i, w, e)
		}
	}
	if evs[0].TxHash != evs[1].TxHash || evs[0].LogIndex == evs[1].LogIndex {
		t.Fatal("deploy và writer_add đầu tiên cùng giao dịch hàm tạo, khác log_index")
	}
}

// Kiểm hợp đồng có lô (isAnchored), liệt kê lô (anchorCount, anchorGroupIdAt); địa chỉ không có mã hợp đồng
// thì mọi lô là không có.
func TestContractReadsForGuardAndReconcile(t *testing.T) {
	c := newSimChain(t)
	c.mine(t)
	a := c.adapter(t, nil, c.writer, nil)
	ctx := ctxT(t)
	b1, b2 := batchOf(t, "doc-1", 2), batchOf(t, "doc-2", 3)
	for _, b := range []Batch{b1, b2} {
		if _, err := a.Submit(ctx, b); err != nil {
			t.Fatal(err)
		}
	}
	other := batchOf(t, "chua-ghi", 1)
	got, err := a.AnchoredOnContract(ctx, []string{b1.GroupID, other.GroupID})
	if err != nil || !got[b1.GroupID] || got[other.GroupID] {
		t.Fatalf("isAnchored: %v %v", got, err)
	}
	n, err := a.AnchorCount(ctx)
	if err != nil || n != 2 {
		t.Fatalf("anchorCount: %d %v", n, err)
	}
	for i, b := range []Batch{b1, b2} {
		id, err := a.AnchorGroupIDAt(ctx, uint64(i))
		if err != nil || id != b.GroupID {
			t.Fatalf("anchorGroupIdAt(%d) = %s %v, muốn %s", i, id, err, b.GroupID)
		}
	}
	empty := c.adapter(t, nil, c.writer, func(cfg *BesuConfig) {
		cfg.Contract = common.HexToAddress("0x00000000000000000000000000000000000000ee")
	})
	got, err = empty.AnchoredOnContract(ctx, []string{b1.GroupID})
	if err != nil || got[b1.GroupID] {
		t.Fatalf("địa chỉ không có hợp đồng: mọi lô là không có, được %v %v", got, err)
	}
}
