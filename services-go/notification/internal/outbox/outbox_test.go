package outbox

import (
	"context"
	"encoding/json"
	"errors"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/santhosh-tekuri/jsonschema/v6"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/requestid"
)

const officerID = "0193b8a4-7c1e-7d2a-9f3b-0000000000e1"

func auditEvent(t *testing.T) Event {
	t.Helper()
	ctx := requestid.With(context.Background(), "req-1")
	at := time.Date(2026, 12, 13, 2, 0, 0, 0, time.FixedZone("ICT", 7*3600))
	e, err := NewOfficerAudit(ctx, Officer{ID: officerID, Label: "Lãnh đạo", RoleCode: "unit_leader", SessionID: "sid-1"},
		Audit{Category: "config_change", ActionCode: "template.publish", ActionLabel: "Phát hành phiên bản mẫu thông báo",
			TargetType: "notification_template_version", TargetID: "0193b8a4-7c1e-7d2a-9f3b-0000000000d1",
			TargetLabel: "case_state_changed@v2", Details: map[string]any{"drafted_by_officer_id": "a", "published_by_officer_id": "b"}}, at)
	if err != nil {
		t.Fatal(err)
	}
	return e
}

// audit.entry_recorded phải khớp schema hợp đồng contracts/events.
func TestAuditMatchesContractSchema(t *testing.T) {
	e := auditEvent(t)
	path, err := filepath.Abs(filepath.Join("..", "..", "..", "..", "contracts", "events", "schemas", "audit.entry_recorded.v1.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	s, err := c.Compile(path)
	if err != nil {
		t.Fatal(err)
	}
	raw, err := json.Marshal(ToEnvelope(e))
	if err != nil {
		t.Fatal(err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := s.Validate(doc); err != nil {
		t.Fatalf("không khớp schema: %v\n%s", err, raw)
	}
	if e.RequestID == nil || *e.RequestID != "req-1" || e.ActorKind != "officer" || *e.ActorID != officerID {
		t.Fatalf("vỏ sự kiện: %+v", e)
	}
	if _, err := NewOfficerAudit(context.Background(), Officer{}, Audit{Category: "config_change", ActionCode: "x"}, time.Now()); err == nil {
		t.Fatal("thiếu tác nhân phải lỗi")
	}
}

type fakeStore struct {
	events []Event
}

func (f *fakeStore) RelayBatch(ctx context.Context, limit int, publish func(context.Context, Event) error) (int, error) {
	n := 0
	for len(f.events) > 0 && n < limit {
		if err := publish(ctx, f.events[0]); err != nil {
			return n, nil
		}
		f.events = f.events[1:]
		n++
	}
	return n, nil
}

type fakePub struct {
	keys []string
	err  error
}

func (p *fakePub) Publish(_ context.Context, key string, _ kafka.Envelope) error {
	if p.err != nil {
		return p.err
	}
	p.keys = append(p.keys, key)
	return nil
}

func TestRelayPublishesByAggregateID(t *testing.T) {
	e1, e2, e3 := auditEvent(t), auditEvent(t), auditEvent(t)
	st := &fakeStore{events: []Event{e1, e2, e3}}
	pub := &fakePub{}
	r := &Relay{Store: st, Publisher: pub, BatchSize: 2}
	n, err := r.RunOnce(context.Background())
	if err != nil || n != 3 || pub.keys[0] != e1.AggregateID {
		t.Fatalf("phát: %d %v %v", n, err, pub.keys)
	}
	st.events = []Event{e1}
	pub.err = errors.New("Kafka không khả dụng")
	if n, _ := r.RunOnce(context.Background()); n != 0 || len(st.events) != 1 {
		t.Fatal("Kafka lỗi thì sự kiện nằm chờ trong hộp thư ra")
	}
	if _, err := PartitionKey(Event{EventName: "khac"}); err == nil {
		t.Fatal("sự kiện ngoài danh mục phải lỗi")
	}
}
