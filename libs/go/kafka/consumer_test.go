package kafka

import (
	"context"
	"encoding/json"
	"errors"
	"strings"
	"sync"
	"testing"

	"github.com/twmb/franz-go/pkg/kgo"

	"gddd-cantho/libs/go/dedup"
	"gddd-cantho/libs/go/retry"
)

type fakeProducer struct {
	mu   sync.Mutex
	recs []*kgo.Record
	err  error
}

func (f *fakeProducer) ProduceSync(_ context.Context, rs ...*kgo.Record) kgo.ProduceResults {
	f.mu.Lock()
	defer f.mu.Unlock()
	var out kgo.ProduceResults
	for _, r := range rs {
		if f.err == nil {
			f.recs = append(f.recs, r)
		}
		out = append(out, kgo.ProduceResult{Record: r, Err: f.err})
	}
	return out
}

type fakeClient struct {
	fakeProducer
	// batches trả lần lượt cho mỗi PollFetches; hết thì gọi cancel và trả rỗng.
	batches   [][]*kgo.Record
	cancel    context.CancelFunc
	polls     int
	allowed   int
	committed []*kgo.Record
}

func (f *fakeClient) PollFetches(context.Context) kgo.Fetches {
	f.polls++
	if len(f.batches) == 0 {
		if f.cancel != nil {
			f.cancel()
		}
		return nil
	}
	recs := f.batches[0]
	f.batches = f.batches[1:]
	return kgo.Fetches{{Topics: []kgo.FetchTopic{{Topic: "gddd.domain.case",
		Partitions: []kgo.FetchPartition{{Records: recs}}}}}}
}

func (f *fakeClient) CommitRecords(ctx context.Context, rs ...*kgo.Record) error {
	if ctx.Err() != nil {
		return ctx.Err()
	}
	f.committed = append(f.committed, rs...)
	return nil
}

func (f *fakeClient) AllowRebalance() { f.allowed++ }

func header(rec *kgo.Record, key string) string {
	for _, h := range rec.Headers {
		if h.Key == key {
			return string(h.Value)
		}
	}
	return ""
}

func record(t *testing.T) *kgo.Record {
	t.Helper()
	rec, err := BuildRecord(context.Background(), "case-1", validEnvelope())
	if err != nil {
		t.Fatal(err)
	}
	rec.Partition, rec.Offset = 2, 41
	return rec
}

func newConsumer(t *testing.T, client *fakeClient, h Handler) *Consumer {
	t.Helper()
	c, err := NewConsumer(client, ConsumerConfig{Service: "notification-service", Handler: h, Dedup: dedup.NewMemory()})
	if err != nil {
		t.Fatal(err)
	}
	return c
}

func TestBuildRecord(t *testing.T) {
	rec := record(t)
	if rec.Topic != "gddd.domain.case" || string(rec.Key) != "case-1" {
		t.Fatalf("topic/khoá sai: %s %s", rec.Topic, rec.Key)
	}
	if header(rec, HeaderEventID) != validEnvelope().EventID || header(rec, HeaderRequestID) != "01JF8K2M4QX7V9ZB3N6T5R8W1A" {
		t.Fatalf("header sai: %+v", rec.Headers)
	}
	if _, err := BuildRecord(context.Background(), "", validEnvelope()); err == nil {
		t.Fatal("thiếu khoá phân vùng phải lỗi")
	}
}

func TestProcessDeduplicatesByEventID(t *testing.T) {
	client := &fakeClient{}
	calls := 0
	c := newConsumer(t, client, func(context.Context, Envelope) error { calls++; return nil })
	ctx := context.Background()
	for i := 0; i < 3; i++ {
		if err := c.Process(ctx, record(t)); err != nil {
			t.Fatal(err)
		}
	}
	if calls != 1 {
		t.Fatalf("QT-E1: handler chạy %d lần cho cùng event_id", calls)
	}
}

func TestProcessRetriesThenDeadLetters(t *testing.T) {
	client := &fakeClient{}
	calls := 0
	c := newConsumer(t, client, func(context.Context, Envelope) error {
		calls++
		return errors.New("gọi 0912345678 lỗi")
	})
	if err := c.Process(context.Background(), record(t)); err != nil {
		t.Fatal(err)
	}
	if calls != 1+retry.MaxRetries {
		t.Fatalf("QT-E2: phải xử lý 1 + 5 lần, được %d", calls)
	}
	if len(client.recs) != 1 {
		t.Fatalf("phải ghi đúng một bản ghi dead letter, được %d", len(client.recs))
	}
	dlt := client.recs[0]
	if dlt.Topic != "gddd.domain.dlt.notification-service" || string(dlt.Key) != "case-1" {
		t.Fatalf("dead letter sai topic/khoá: %s %s", dlt.Topic, dlt.Key)
	}
	if header(dlt, HeaderDLTAttempts) != "6" || header(dlt, HeaderDLTOffset) != "41" || header(dlt, HeaderEventID) == "" {
		t.Fatalf("header dead letter thiếu: %+v", dlt.Headers)
	}
	if strings.Contains(header(dlt, HeaderDLTError), "0912345678") {
		t.Fatal("lý do lỗi trong dead letter phải che dữ liệu cá nhân")
	}
}

func TestProcessSucceedsAfterTransientFailure(t *testing.T) {
	client := &fakeClient{}
	calls := 0
	c := newConsumer(t, client, func(context.Context, Envelope) error {
		calls++
		if calls < 3 {
			return errors.New("tạm thời")
		}
		return nil
	})
	if err := c.Process(context.Background(), record(t)); err != nil || calls != 3 || len(client.recs) != 0 {
		t.Fatalf("err=%v calls=%d dlt=%d", err, calls, len(client.recs))
	}
}

func TestProcessPermanentGoesStraightToDLT(t *testing.T) {
	client := &fakeClient{}
	calls := 0
	c := newConsumer(t, client, func(context.Context, Envelope) error {
		calls++
		return retry.Permanent(errors.New("payload sai"))
	})
	if err := c.Process(context.Background(), record(t)); err != nil || calls != 1 || len(client.recs) != 1 {
		t.Fatalf("err=%v calls=%d dlt=%d", err, calls, len(client.recs))
	}
}

func TestProcessInvalidEnvelopeGoesToDLT(t *testing.T) {
	client := &fakeClient{}
	c := newConsumer(t, client, func(context.Context, Envelope) error { t.Fatal("không được gọi handler"); return nil })
	bad := &kgo.Record{Topic: "gddd.domain.case", Key: []byte("k"), Value: json.RawMessage(`{"event_id":"x"}`)}
	if err := c.Process(context.Background(), bad); err != nil || len(client.recs) != 1 {
		t.Fatalf("err=%v dlt=%d", err, len(client.recs))
	}
	if header(client.recs[0], HeaderDLTAttempts) != "0" {
		t.Fatal("vỏ sai vào dead letter mà không thử")
	}
}

// Ghi dead letter lỗi thì không được coi là xong: không bỏ thông điệp.
func TestProcessDLTFailureIsReturned(t *testing.T) {
	client := &fakeClient{fakeProducer: fakeProducer{err: errors.New("broker down")}}
	c := newConsumer(t, client, func(context.Context, Envelope) error { return retry.Permanent(errors.New("x")) })
	if err := c.Process(context.Background(), record(t)); err == nil {
		t.Fatal("phải trả lỗi để không commit")
	}
}

func TestNewConsumerValidates(t *testing.T) {
	if _, err := NewConsumer(&fakeClient{}, ConsumerConfig{Service: "s", Handler: func(context.Context, Envelope) error { return nil }}); err == nil {
		t.Fatal("thiếu Dedup phải lỗi")
	}
	if _, err := NewProducer(nil); err == nil {
		t.Fatal("thiếu client phải lỗi")
	}
}

// Run phải commit bản ghi đã xử lý và gọi AllowRebalance sau mỗi lượt poll, kể cả lượt cuối
// khi ctx huỷ; thiếu AllowRebalance thì Close của client treo khi rời nhóm.
func TestRunCommitsAndAlwaysAllowsRebalance(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	client := &fakeClient{cancel: cancel}
	client.batches = [][]*kgo.Record{{record(t)}, {record(t)}}
	calls := 0
	c := newConsumer(t, client, func(context.Context, Envelope) error { calls++; return nil })
	if err := c.Run(ctx); err != nil {
		t.Fatal(err)
	}
	if calls != 1 || len(client.committed) != 2 {
		t.Fatalf("handler %d lần, commit %d bản ghi", calls, len(client.committed))
	}
	if client.allowed != client.polls {
		t.Fatalf("AllowRebalance %d lần cho %d lượt poll", client.allowed, client.polls)
	}
}

func TestRunStopsOnDeadLetterFailureWithoutCommit(t *testing.T) {
	client := &fakeClient{fakeProducer: fakeProducer{err: errors.New("broker down")}}
	client.batches = [][]*kgo.Record{{record(t)}}
	c := newConsumer(t, client, func(context.Context, Envelope) error { return retry.Permanent(errors.New("x")) })
	if err := c.Run(context.Background()); err == nil {
		t.Fatal("phải trả lỗi")
	}
	if len(client.committed) != 0 || client.allowed != client.polls {
		t.Fatalf("không được commit; allowed=%d polls=%d", client.allowed, client.polls)
	}
}
