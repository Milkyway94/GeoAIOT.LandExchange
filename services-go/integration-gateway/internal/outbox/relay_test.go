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
	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// schemasDir là contracts/events/schemas tính từ thư mục gói.
var schemasDir = filepath.Join("..", "..", "..", "..", "contracts", "events", "schemas")

func validate(t *testing.T, ev events.Outbox) {
	t.Helper()
	path, err := filepath.Abs(filepath.Join(schemasDir, ev.EventName+".v1.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	s, err := c.Compile(path)
	if err != nil {
		t.Fatalf("biên dịch schema %s: %v", ev.EventName, err)
	}
	raw, err := json.Marshal(ToEnvelope(ev))
	if err != nil {
		t.Fatal(err)
	}
	doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
	if err != nil {
		t.Fatal(err)
	}
	if err := s.Validate(doc); err != nil {
		t.Fatalf("%s không khớp schema hợp đồng: %v\n%s", ev.EventName, err, raw)
	}
}

// Mọi sự kiện service phát phải khớp schema trong contracts/events.
func TestEventsMatchContractSchemas(t *testing.T) {
	ctx := requestid.With(context.Background(), "req-1")
	at := time.Date(2026, 12, 10, 2, 0, 0, 0, time.FixedZone("ICT", 7*3600))
	job := events.NewID()
	errID := events.NewID()
	lat := 1500
	build := []func() (events.Outbox, error){
		func() (events.Outbox, error) { return events.NewSyncStarted(ctx, job, "ilis", "ilis_full", at) },
		func() (events.Outbox, error) { return events.NewSyncCompleted(ctx, job, "partial", 8, 2, at) },
		func() (events.Outbox, error) {
			return events.NewSyncFailed(context.Background(), job, "ilis", "transport: iLIS không phản hồi", at)
		},
		func() (events.Outbox, error) { return events.NewSyncFailed(ctx, job, "ilis", "", at) },
		func() (events.Outbox, error) {
			return events.NewSyncErrorQueued(ctx, errID, "e_addr_unresolved", "", 1, at)
		},
		func() (events.Outbox, error) {
			return events.NewSyncErrorQueued(ctx, errID, "e_mismatch_owner", events.NewID(), 3, at)
		},
		// T2.10b: quyết định của cán bộ sang land-parcel-service (QT-I6).
		func() (events.Outbox, error) {
			return events.NewSyncErrorResolved(ctx, events.Officer{ID: events.NewID(), Label: "Cán bộ"},
				events.SyncErrorResolution{SyncErrorID: errID, ParcelID: events.NewID(), IlisParcelID: "ILIS-GL-000001",
					Action: "confirm_external", UnlockParcel: true}, at)
		},
		func() (events.Outbox, error) {
			return events.NewSyncErrorResolved(ctx, events.Officer{ID: events.NewID(), Label: "Cán bộ"},
				events.SyncErrorResolution{SyncErrorID: errID, Action: "select_admin_unit", AdminUnitCode: "92TA"}, at)
		},
		func() (events.Outbox, error) { return events.NewIntegrationDegraded(ctx, "ilis", &lat, "closed", at) },
		func() (events.Outbox, error) { return events.NewIntegrationDegraded(ctx, "ilis", nil, "open", at) },
		func() (events.Outbox, error) {
			return events.NewAuditEntry(ctx, events.Audit{ActionCode: "sync_error.queue", ActionLabel: "Phát hiện lệch",
				TargetType: "sync_error_queue", TargetID: errID, TargetLabel: "ILIS-GL-000001", Result: "needs_review",
				AdminUnitCode: "92TA", Details: map[string]any{"error_code": "e_area_diff"}}, at)
		},
		func() (events.Outbox, error) {
			return events.NewAuditEntry(ctx, events.Audit{ActionCode: "webhook.signature_invalid", ActionLabel: "Webhook sai chữ ký",
				Result: "failure", IsSensitive: true}, at)
		},
		// T2.10: quyết định của cán bộ, kèm ledger_record sync_error_resolution.
		func() (events.Outbox, error) {
			return events.NewOfficerAuditEntry(ctx, events.Officer{ID: events.NewID(), Label: "Cán bộ", RoleCode: "verification_officer",
				SessionID: "sid-1"}, events.OfficerAudit{Category: "data_edit",
				Audit: events.Audit{ActionCode: "sync_error.resolve", ActionLabel: "Quyết định xử lý lệch", TargetType: "sync_error_queue",
					TargetID: errID, Result: "success", AdminUnitCode: "92TA", Details: map[string]any{"resolution_action": "confirm_platform"}},
				Ledger: &events.LedgerRecord{RecordType: "sync_error_resolution", RecordID: errID, SourceTable: "sync_error_queue",
					RecordHash: strings.Repeat("ab", 32)}}, at)
		},
		func() (events.Outbox, error) {
			return events.NewOfficerAuditEntry(ctx, events.Officer{ID: events.NewID(), Label: "Cán bộ"},
				events.OfficerAudit{Category: "data_access", Audit: events.Audit{ActionCode: "sync_error.read",
					ActionLabel: "Xem dữ liệu đối chiếu", TargetType: "sync_error_queue", TargetID: errID, Result: "success",
					IsSensitive: true}}, at)
		},
	}
	for _, b := range build {
		ev, err := b()
		if err != nil {
			t.Fatal(err)
		}
		t.Run(ev.EventName, func(t *testing.T) {
			validate(t, ev)
			if _, err := events.PartitionKey(ev.EventName, ev.AggregateID, ev.Payload); err != nil {
				t.Fatal(err)
			}
		})
	}
}

type fakePublisher struct {
	keys []string
	envs []kafka.Envelope
	fail bool
}

func (f *fakePublisher) Publish(_ context.Context, key string, env kafka.Envelope) error {
	if f.fail {
		return errors.New("broker không khả dụng")
	}
	f.keys = append(f.keys, key)
	f.envs = append(f.envs, env)
	return nil
}

func TestPublishOneUsesCatalogPartitionKey(t *testing.T) {
	job := events.NewID()
	ev, _ := events.NewSyncStarted(context.Background(), job, "ilis", "ilis_delta", time.Now())
	p := &fakePublisher{}
	if err := PublishOne(context.Background(), p, ev); err != nil {
		t.Fatal(err)
	}
	if p.keys[0] != job || p.envs[0].EventID != ev.ID || kafka.TopicForEvent(ev.EventName) != "gddd.domain.sync" {
		t.Fatalf("%v %+v", p.keys, p.envs[0])
	}
	deg, _ := events.NewIntegrationDegraded(context.Background(), "ilis", nil, "open", time.Now())
	if err := PublishOne(context.Background(), p, deg); err != nil || p.keys[1] != "ilis" {
		t.Fatal(err, p.keys)
	}
	if _, err := events.PartitionKey("case.created", "x", json.RawMessage(`{}`)); err == nil {
		t.Fatal("sự kiện ngoài danh mục phát phải lỗi")
	}
}

type fakeStore struct {
	pending []events.Outbox
	sent    int
}

func (s *fakeStore) RelayBatch(ctx context.Context, limit int, publish func(context.Context, events.Outbox) error) (int, error) {
	n := 0
	for len(s.pending) > 0 && n < limit {
		if err := publish(ctx, s.pending[0]); err != nil {
			return n, nil
		}
		s.pending = s.pending[1:]
		n++
		s.sent++
	}
	return n, nil
}

func TestRelayRunOnceDrainsAndKeepsOnFailure(t *testing.T) {
	st := &fakeStore{}
	for i := 0; i < 5; i++ {
		ev, _ := events.NewSyncStarted(context.Background(), events.NewID(), "ilis", "ilis_full", time.Now())
		st.pending = append(st.pending, ev)
	}
	pub := &fakePublisher{fail: true}
	r := &Relay{Store: st, Publisher: pub, BatchSize: 2}
	if n, _ := r.RunOnce(context.Background()); n != 0 || len(st.pending) != 5 {
		t.Fatal("Kafka lỗi thì sự kiện ở lại hộp thư ra")
	}
	pub.fail = false
	if n, _ := r.RunOnce(context.Background()); n != 5 || len(st.pending) != 0 {
		t.Fatalf("phát %d", n)
	}
}
