package anchoring

import (
	"context"
	"errors"
	"sync"
	"testing"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

type stubLock struct {
	held bool
	err  error
}

func (l stubLock) Hold(context.Context) (bool, error) { return l.held, l.err }

// Một bản sao chạy vòng gửi Besu (khoá tư vấn, task T5.5): bản sao không giữ khoá bỏ qua; lớp 1 không có
// khoá nên luôn chạy; điều kiện trước khi gửi (kiểm hợp đồng) chưa đạt thì lô Besu nằm chờ.
func TestMayRunHonoursExclusiveLockAndReady(t *testing.T) {
	ctx := context.Background()
	w := worker(t, &fakeStore{}, stubAdapter{n: ledger.NetworkLocalHashChain}, stubAdapter{n: ledger.NetworkBesu}, nil)
	w.Exclusive = map[ledger.Network]Locker{ledger.NetworkBesu: stubLock{held: false}}
	leader := false
	if w.mayRun(ctx, ledger.NetworkBesu, &leader) {
		t.Fatal("không giữ khoá thì không gửi Besu")
	}
	if !w.mayRun(ctx, ledger.NetworkLocalHashChain, &leader) {
		t.Fatal("lớp 1 không bị khoá vòng gửi Besu ảnh hưởng")
	}
	w.Exclusive[ledger.NetworkBesu] = stubLock{err: errors.New("mất kết nối")}
	if w.mayRun(ctx, ledger.NetworkBesu, &leader) {
		t.Fatal("không kiểm được khoá thì bỏ lượt")
	}
	w.Exclusive[ledger.NetworkBesu] = stubLock{held: true}
	if !w.mayRun(ctx, ledger.NetworkBesu, &leader) || !leader {
		t.Fatal("giữ khoá thì gửi")
	}
	w.Ready = map[ledger.Network]func(context.Context) error{ledger.NetworkBesu: func(context.Context) error { return errors.New("hợp đồng sai") }}
	if w.mayRun(ctx, ledger.NetworkBesu, &leader) {
		t.Fatal("kiểm hợp đồng chưa đạt thì lô Besu nằm chờ")
	}
}

// Vòng gửi thật (runLayer) của bản sao không giữ khoá không gọi Adapter; giữ khoá thì gửi.
func TestRunLayerSkipsWithoutLock(t *testing.T) {
	for _, held := range []bool{false, true} {
		st := &fakeStore{anchors: map[ledger.Network][]store.Anchor{ledger.NetworkBesu: {{ID: "b1", Network: ledger.NetworkBesu}}}}
		w := worker(t, st, stubAdapter{n: ledger.NetworkLocalHashChain}, stubAdapter{n: ledger.NetworkBesu}, nil)
		w.PollInterval = 5 * time.Millisecond
		w.Exclusive = map[ledger.Network]Locker{ledger.NetworkBesu: stubLock{held: held}}
		ctx, cancel := context.WithCancel(context.Background())
		var wg sync.WaitGroup
		wg.Add(1)
		go func() { defer wg.Done(); w.runLayer(ctx, ledger.NetworkBesu) }()
		time.Sleep(50 * time.Millisecond)
		cancel()
		wg.Wait()
		if got := len(st.receipts) > 0; got != held {
			t.Fatalf("giữ khoá = %v nhưng có gửi = %v", held, got)
		}
	}
}
