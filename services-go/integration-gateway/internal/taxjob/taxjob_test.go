package taxjob

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
)

type fakeStore struct {
	due       []store.TaxTracking
	completed map[string]store.TaxResult
	abandoned map[string][]events.Outbox
}

func (f *fakeStore) ClaimDueTaxDeclarations(context.Context, time.Time, time.Time, int) ([]store.TaxTracking, error) {
	return f.due, nil
}

func (f *fakeStore) CompleteTaxDeclaration(_ context.Context, id string, res store.TaxResult) (bool, error) {
	f.completed[id] = res
	return true, nil
}

func (f *fakeStore) AbandonTaxDeclaration(_ context.Context, id string, _ time.Time, evs ...events.Outbox) (bool, error) {
	f.abandoned[id] = evs
	return true, nil
}

type fakeTax map[string]tax.Declaration

func (f fakeTax) GetDeclaration(_ context.Context, id string) (tax.Declaration, error) {
	d, ok := f[id]
	if !ok {
		return tax.Declaration{}, errors.New("không gọi được")
	}
	return d, nil
}

func TestRunOnce(t *testing.T) {
	at := time.Date(2026, 12, 14, 3, 0, 0, 0, time.UTC)
	tr := func(id, decl string, polls int) store.TaxTracking {
		return store.TaxTracking{ID: id, DeclarationRef: id, DeclarationID: decl, CaseID: "0193b8a4-7c1e-7d2a-9f3b-000000000011",
			CaseCode: "CT-NK-001-0001", Status: tax.StatusProcessing, PollCount: polls}
	}
	st := &fakeStore{due: []store.TaxTracking{tr("a", "TK-A", 1), tr("b", "TK-B", 1), tr("c", "TK-C", 5), tr("d", "TK-LOI", 5)},
		completed: map[string]store.TaxResult{}, abandoned: map[string][]events.Outbox{}}
	reason := "Thiếu hồ sơ gốc"
	taxes := fakeTax{
		"TK-A": {ID: "TK-A", Status: tax.StatusRejected, RejectReason: &reason},
		"TK-B": {ID: "TK-B", Status: tax.StatusProcessing},
		"TK-C": {ID: "TK-C", Status: tax.StatusProcessing},
	}
	p := &Poller{Store: st, Tax: taxes, Interval: time.Minute, MaxPolls: 5, BatchSize: 10,
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil)), Now: func() time.Time { return at }}
	n, err := p.RunOnce(context.Background())
	if err != nil || n != 1 {
		t.Fatalf("%d %v", n, err)
	}
	res, ok := st.completed["a"]
	if !ok || res.Status != tax.StatusRejected {
		t.Fatal("tờ khai bị từ chối phải ghi kết quả")
	}
	if ev, err := res.Event("0193b8a4-7c1e-7d2a-9f3b-000000000012"); err != nil || ev.EventName != events.TaxNoticeReceived {
		t.Fatal(err)
	}
	if _, ok := st.completed["b"]; ok {
		t.Fatal("còn processing thì không ghi kết quả")
	}
	if len(st.abandoned["b"]) != 0 || len(st.abandoned["c"]) != 1 || len(st.abandoned["d"]) != 1 {
		t.Fatalf("quá số lần tối đa phải bỏ theo dõi kèm kiểm toán: %v", st.abandoned)
	}
	p.MaxPolls = 0
	st.abandoned = map[string][]events.Outbox{}
	if _, err := p.RunOnce(context.Background()); err != nil || len(st.abandoned) != 0 {
		t.Fatal("MaxPolls = 0: không tự bỏ theo dõi")
	}
}
