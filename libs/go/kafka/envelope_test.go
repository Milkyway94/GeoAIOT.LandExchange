package kafka

import (
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/santhosh-tekuri/jsonschema/v6"
	"gopkg.in/yaml.v3"
)

const eventsDir = "../../../contracts/events"

func ptr(s string) *string { return &s }

func validEnvelope() Envelope {
	return Envelope{
		EventID:       "0193b8a4-7c1e-7d2a-9f3b-1a2b3c4d5e6f",
		EventName:     "case.submitted",
		EventVersion:  1,
		OccurredAt:    time.Date(2026, 12, 8, 14, 32, 8, 123456789, time.FixedZone("ICT", 7*3600)),
		AggregateType: "transaction_case",
		AggregateID:   "0193b8a4-7c1e-7d2a-9f3b-000000000001",
		Actor:         Actor{Kind: ActorCitizen, ID: ptr("0193b8a4-7c1e-7d2a-9f3b-000000000002"), Label: "Nguyễn V•• A"},
		RequestID:     ptr("01JF8K2M4QX7V9ZB3N6T5R8W1A"),
		Payload:       json.RawMessage(`{"case_id":"0193b8a4-7c1e-7d2a-9f3b-000000000001"}`),
	}
}

func compileEnvelopeSchema(t *testing.T) *jsonschema.Schema {
	t.Helper()
	path, err := filepath.Abs(filepath.Join(eventsDir, "common", "envelope.v1.schema.json"))
	if err != nil {
		t.Fatal(err)
	}
	c := jsonschema.NewCompiler()
	c.AssertFormat()
	s, err := c.Compile(path)
	if err != nil {
		t.Fatalf("biên dịch envelope.v1.schema.json: %v", err)
	}
	return s
}

// Vỏ do thư viện sinh phải hợp lệ theo đúng tệp schema của hợp đồng.
func TestEnvelopeMatchesContractSchema(t *testing.T) {
	schema := compileEnvelopeSchema(t)
	cases := map[string]Envelope{"citizen": validEnvelope()}
	sys := validEnvelope()
	sys.Actor = Actor{Kind: ActorSystem, Label: "Tác vụ nền"}
	sys.RequestID = nil
	sys.OccurredAt = time.Date(2026, 12, 8, 7, 0, 0, 0, time.UTC)
	cases["system"] = sys
	for name, env := range cases {
		t.Run(name, func(t *testing.T) {
			raw, err := json.Marshal(env)
			if err != nil {
				t.Fatal(err)
			}
			doc, err := jsonschema.UnmarshalJSON(strings.NewReader(string(raw)))
			if err != nil {
				t.Fatal(err)
			}
			if err := schema.Validate(doc); err != nil {
				t.Fatalf("vỏ không khớp schema hợp đồng: %v\n%s", err, raw)
			}
		})
	}
}

func TestEnvelopeRoundTripAndUnknownFields(t *testing.T) {
	raw, err := json.Marshal(validEnvelope())
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(string(raw), `"occurred_at":"2026-12-08T14:32:08.123456+07:00"`) {
		t.Fatalf("occurred_at phải có múi giờ và tối đa 6 chữ số thập phân: %s", raw)
	}
	// QT-E4: bên tiêu thụ bỏ qua trường lạ.
	withExtra := strings.Replace(string(raw), `{"event_id"`, `{"future_field":1,"event_id"`, 1)
	var got Envelope
	if err := json.Unmarshal([]byte(withExtra), &got); err != nil {
		t.Fatal(err)
	}
	if got.EventID != validEnvelope().EventID || got.Prefix() != "case" || *got.RequestID != "01JF8K2M4QX7V9ZB3N6T5R8W1A" {
		t.Fatalf("đọc lại sai: %+v", got)
	}
}

func TestEnvelopeValidation(t *testing.T) {
	tests := []struct {
		name   string
		mutate func(*Envelope)
	}{
		{"event_id chữ hoa", func(e *Envelope) { e.EventID = strings.ToUpper(e.EventID) }},
		{"event_name sai dạng", func(e *Envelope) { e.EventName = "CaseSubmitted" }},
		{"event_version 0", func(e *Envelope) { e.EventVersion = 0 }},
		{"thiếu occurred_at", func(e *Envelope) { e.OccurredAt = time.Time{} }},
		{"aggregate_type sai", func(e *Envelope) { e.AggregateType = "TransactionCase" }},
		{"thiếu aggregate_id", func(e *Envelope) { e.AggregateID = "" }},
		{"actor kind lạ", func(e *Envelope) { e.Actor.Kind = "admin" }},
		{"system có id", func(e *Envelope) { e.Actor = Actor{Kind: ActorSystem, ID: ptr(e.EventID), Label: "x"} }},
		{"thiếu label", func(e *Envelope) { e.Actor.Label = "" }},
		{"request_id rỗng", func(e *Envelope) { e.RequestID = ptr("") }},
		{"payload mảng", func(e *Envelope) { e.Payload = json.RawMessage(`[1]`) }},
		{"payload rỗng", func(e *Envelope) { e.Payload = nil }},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			env := validEnvelope()
			tc.mutate(&env)
			if err := env.Validate(); !errors.Is(err, ErrInvalidEnvelope) {
				t.Fatalf("phải lỗi ErrInvalidEnvelope, được %v", err)
			}
			if _, err := json.Marshal(env); err == nil {
				t.Fatal("Marshal phải từ chối vỏ sai")
			}
		})
	}
	var e Envelope
	if err := json.Unmarshal([]byte(`{"event_id":"x"}`), &e); !errors.Is(err, ErrInvalidEnvelope) {
		t.Fatalf("đọc vỏ thiếu trường phải lỗi: %v", err)
	}
}

type catalog struct {
	Transport struct {
		Kafka struct {
			DeadLetterTopicPattern string `yaml:"dead_letter_topic_pattern"`
		} `yaml:"kafka"`
		ConsumerPolicy struct {
			DedupKey      string `yaml:"dedup_key"`
			DedupTTLHours int    `yaml:"dedup_ttl_hours"`
			MaxRetries    int    `yaml:"max_retries"`
		} `yaml:"consumer_policy"`
	} `yaml:"transport"`
	Services []string `yaml:"services"`
	Events   []struct {
		Name       string `yaml:"name"`
		KafkaTopic string `yaml:"kafka_topic"`
	} `yaml:"events"`
}

// Quy ước topic của thư viện phải khớp từng sự kiện trong catalog.yaml.
func TestTopicsMatchCatalog(t *testing.T) {
	raw, err := os.ReadFile(filepath.Join(eventsDir, "catalog.yaml"))
	if err != nil {
		t.Fatal(err)
	}
	var c catalog
	if err := yaml.Unmarshal(raw, &c); err != nil {
		t.Fatal(err)
	}
	if len(c.Events) == 0 {
		t.Fatal("catalog.yaml không có sự kiện")
	}
	for _, ev := range c.Events {
		if got := TopicForEvent(ev.Name); got != ev.KafkaTopic {
			t.Errorf("%s: thư viện chọn %s, catalog ghi %s", ev.Name, got, ev.KafkaTopic)
		}
	}
	if c.Transport.Kafka.DeadLetterTopicPattern != "gddd.domain.dlt.<tên service tiêu thụ>" {
		t.Errorf("mẫu dead letter trong catalog đổi: %q", c.Transport.Kafka.DeadLetterTopicPattern)
	}
	for _, svc := range c.Services {
		if DeadLetterTopic(svc) != "gddd.domain.dlt."+svc {
			t.Errorf("dead letter của %s sai", svc)
		}
	}
	p := c.Transport.ConsumerPolicy
	if p.DedupKey != "event_id" || p.DedupTTLHours != 24 || p.MaxRetries != 5 {
		t.Errorf("consumer_policy đổi, cần cập nhật dedup/retry: %+v", p)
	}
}
