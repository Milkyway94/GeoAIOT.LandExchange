package anchoring

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"testing"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

type failure struct {
	id        string
	permanent bool
}

type fakeStore struct {
	anchors  map[ledger.Network][]store.Anchor
	receipts []string
	failures []failure
	cross    map[string]ledger.CrossCheck
	primary  store.Anchor
}

func (f *fakeStore) BuildBatch(context.Context, int, []ledger.Layer) (int, error) { return 0, nil }
func (f *fakeStore) UnconfirmedAnchors(_ context.Context, n ledger.Network, _ int) ([]store.Anchor, error) {
	return f.anchors[n], nil
}
func (f *fakeStore) PendingCrossChecks(context.Context, int) ([]store.Anchor, error) {
	return f.anchors[ledger.NetworkBesu], nil
}
func (f *fakeStore) GroupPrimary(context.Context, string) (store.Anchor, error) {
	return f.primary, nil
}
func (f *fakeStore) BatchOf(context.Context, store.Anchor) (ledger.Batch, error) {
	return ledger.Batch{}, nil
}
func (f *fakeStore) MarkReceipt(_ context.Context, a store.Anchor, _ ledger.Receipt, _ time.Time) error {
	f.receipts = append(f.receipts, a.ID)
	return nil
}
func (f *fakeStore) MarkFailure(_ context.Context, a store.Anchor, _ error, permanent bool, _ time.Time) error {
	f.failures = append(f.failures, failure{a.ID, permanent})
	return nil
}
func (f *fakeStore) MarkCrossCheck(_ context.Context, id string, r ledger.CrossCheck, _ string, _ time.Time) error {
	if f.cross == nil {
		f.cross = map[string]ledger.CrossCheck{}
	}
	f.cross[id] = r
	return nil
}

type stubAdapter struct {
	n         ledger.Network
	submitErr error
	verifyErr error
}

func (s stubAdapter) Network() ledger.Network { return s.n }
func (s stubAdapter) Submit(context.Context, ledger.Batch) (ledger.Receipt, error) {
	return ledger.Receipt{Status: ledger.StatusConfirmed}, s.submitErr
}
func (s stubAdapter) Verify(context.Context, ledger.Batch) error { return s.verifyErr }
func (s stubAdapter) Health(context.Context) ledger.Health       { return ledger.HealthHealthy }

func worker(t *testing.T, st *fakeStore, local, besu ledger.Adapter, layers []ledger.Layer) *Worker {
	t.Helper()
	reg, err := ledger.NewRegistry(local, besu, ledger.NDAChainAdapter{})
	if err != nil {
		t.Fatal(err)
	}
	return &Worker{Store: st, Registry: reg, Layers: layers, Backoff: func(int) time.Duration { return time.Hour },
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil)), Now: func() time.Time { return time.Unix(1_800_000_000, 0) }}
}

func TestNotImplementedLayerStaysPending(t *testing.T) {
	st := &fakeStore{anchors: map[ledger.Network][]store.Anchor{
		ledger.NetworkBesu:           {{ID: "b1", Network: ledger.NetworkBesu}, {ID: "b2", Network: ledger.NetworkBesu}},
		ledger.NetworkLocalHashChain: {{ID: "l1", Network: ledger.NetworkLocalHashChain}},
	}}
	layers, _ := ledger.Layers(ledger.NetworkBesu, nil)
	w := worker(t, st, stubAdapter{n: ledger.NetworkLocalHashChain}, ledger.BesuAdapter{}, layers)
	if err := w.SubmitOnce(context.Background()); err != nil {
		t.Fatal(err)
	}
	if len(st.failures) != 1 || st.failures[0] != (failure{"b1", false}) {
		t.Fatalf("lớp chưa hiện thực: lô nằm chờ (không failed), lô sau không vượt: %+v", st.failures)
	}
	if len(st.receipts) != 1 || st.receipts[0] != "l1" {
		t.Fatal("lớp 1 archive vẫn được ghi")
	}
}

func TestIntegrityErrorIsFailed(t *testing.T) {
	st := &fakeStore{anchors: map[ledger.Network][]store.Anchor{ledger.NetworkLocalHashChain: {{ID: "l1"}}}}
	layers, _ := ledger.Layers(ledger.NetworkLocalHashChain, nil)
	w := worker(t, st, stubAdapter{n: ledger.NetworkLocalHashChain, submitErr: ledger.ErrIntegrity}, ledger.BesuAdapter{}, layers)
	_ = w.SubmitOnce(context.Background())
	if len(st.failures) != 1 || !st.failures[0].permanent || len(st.receipts) != 0 {
		t.Fatalf("sai lệch toàn vẹn: failed, không xác nhận: %+v", st.failures)
	}
}

func TestBackoffDefersRetry(t *testing.T) {
	st := &fakeStore{anchors: map[ledger.Network][]store.Anchor{ledger.NetworkLocalHashChain: {
		{ID: "l1", RetryCount: 1, UpdatedAt: time.Unix(1_800_000_000, 0).Add(-time.Minute)}}}}
	layers, _ := ledger.Layers(ledger.NetworkLocalHashChain, nil)
	w := worker(t, st, stubAdapter{n: ledger.NetworkLocalHashChain}, ledger.BesuAdapter{}, layers)
	_ = w.SubmitOnce(context.Background())
	if len(st.receipts) != 0 {
		t.Fatal("chưa hết giãn cách thì chưa gửi lại")
	}
}

func TestCrossCheck(t *testing.T) {
	root := []byte{1}
	cases := []struct {
		name   string
		root   []byte
		verify error
		want   ledger.CrossCheck
	}{
		{"khớp", root, nil, ledger.CrossMatched},
		{"gốc khác", []byte{2}, nil, ledger.CrossMismatched},
		{"lớp phụ báo sai lệch", root, ledger.ErrIntegrity, ledger.CrossMismatched},
		{"lỗi tạm thời giữ pending", root, errors.New("mạng"), ""},
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			st := &fakeStore{anchors: map[ledger.Network][]store.Anchor{ledger.NetworkBesu: {{ID: "s1", Network: ledger.NetworkBesu, MerkleRoot: c.root}}},
				primary: store.Anchor{Status: ledger.StatusConfirmed, MerkleRoot: root}}
			layers, _ := ledger.Layers(ledger.NetworkLocalHashChain, ptr(ledger.NetworkBesu))
			w := worker(t, st, stubAdapter{n: ledger.NetworkLocalHashChain}, stubAdapter{n: ledger.NetworkBesu, verifyErr: c.verify}, layers)
			if err := w.CrossCheckOnce(context.Background()); err != nil {
				t.Fatal(err)
			}
			if st.cross["s1"] != c.want {
				t.Fatalf("muốn %q, được %q", c.want, st.cross["s1"])
			}
		})
	}
}

func ptr(n ledger.Network) *ledger.Network { return &n }
