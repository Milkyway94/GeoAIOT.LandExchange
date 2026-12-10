package kafka

import (
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"regexp"
	"strings"
	"time"

	"github.com/google/uuid"
)

// Envelope là vỏ chung của sự kiện, khớp contracts/events/common/envelope.v1.schema.json.
// Tên trường giữ đúng chương 04 (event_name, event_version). Bên phát dựng đúng chín trường
// này; bên tiêu thụ bỏ qua trường lạ (QT-E4) vì encoding/json bỏ qua khoá không khai báo.
type Envelope struct {
	EventID       string
	EventName     string
	EventVersion  int
	OccurredAt    time.Time
	AggregateType string
	AggregateID   string
	Actor         Actor
	// RequestID là X-Request-Id gây ra sự kiện; nil khi tác vụ nền sinh ra.
	RequestID *string
	// Payload là đối tượng JSON; schema riêng của sự kiện ràng buộc chi tiết.
	Payload json.RawMessage
}

// Actor là tác nhân gây ra sự kiện (outbox_event.actor_kind, actor_id, actor_label).
type Actor struct {
	Kind ActorKind `json:"kind"`
	// ID là officer.id hoặc citizen.id; nil khi Kind là system hoặc unknown.
	ID *string `json:"id"`
	// Label: khi Kind là citizen chỉ chứa dạng đã che một phần (QT-E3).
	Label string `json:"label"`
}

// ActorKind lấy đúng miền giá trị chk_audit_actor_kind (types.v1.schema.json actor_kind).
type ActorKind string

// Giá trị ActorKind.
const (
	ActorOfficer ActorKind = "officer"
	ActorCitizen ActorKind = "citizen"
	ActorSystem  ActorKind = "system"
	ActorUnknown ActorKind = "unknown"
)

var (
	uuidPattern          = regexp.MustCompile(`^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$`)
	eventNamePattern     = regexp.MustCompile(`^[a-z][a-z_]*\.[a-z][a-z_]*$`)
	aggregateTypePattern = regexp.MustCompile(`^[a-z][a-z0-9_]*$`)
)

// timestampLayout: RFC 3339 có múi giờ, tối đa 6 chữ số thập phân giây (types.v1 timestamp).
const timestampLayout = "2006-01-02T15:04:05.999999Z07:00"

// ErrInvalidEnvelope bọc mọi lỗi kiểm vỏ sự kiện.
var ErrInvalidEnvelope = errors.New("vỏ sự kiện không hợp lệ")

// NewEventID sinh event_id dạng UUID v7 chữ thường (ADR-012). Bên phát qua outbox dùng
// outbox_event.id thay vì sinh mới.
func NewEventID() string {
	id, err := uuid.NewV7()
	if err != nil {
		return uuid.NewString()
	}
	return id.String()
}

// Validate kiểm vỏ theo envelope.v1.schema.json.
func (e Envelope) Validate() error {
	var problems []string
	add := func(format string, args ...any) { problems = append(problems, fmt.Sprintf(format, args...)) }
	if !uuidPattern.MatchString(e.EventID) {
		add("event_id phải là UUID chữ thường, được %q", e.EventID)
	}
	if !eventNamePattern.MatchString(e.EventName) {
		add("event_name sai dạng <tiền tố>.<việc>: %q", e.EventName)
	}
	if e.EventVersion < 1 {
		add("event_version phải >= 1")
	}
	if e.OccurredAt.IsZero() {
		add("thiếu occurred_at")
	}
	if !aggregateTypePattern.MatchString(e.AggregateType) {
		add("aggregate_type sai dạng: %q", e.AggregateType)
	}
	if e.AggregateID == "" {
		add("thiếu aggregate_id")
	}
	problems = append(problems, e.Actor.problems()...)
	if e.RequestID != nil && *e.RequestID == "" {
		add("request_id là null hoặc chuỗi khác rỗng")
	}
	if !isJSONObject(e.Payload) {
		add("payload phải là đối tượng JSON")
	}
	if len(problems) > 0 {
		return fmt.Errorf("%w: %s", ErrInvalidEnvelope, strings.Join(problems, "; "))
	}
	return nil
}

func (a Actor) problems() []string {
	var out []string
	switch a.Kind {
	case ActorOfficer, ActorCitizen:
		if a.ID != nil && !uuidPattern.MatchString(*a.ID) {
			out = append(out, fmt.Sprintf("actor.id phải là UUID chữ thường, được %q", *a.ID))
		}
	case ActorSystem, ActorUnknown:
		if a.ID != nil {
			out = append(out, "actor.id phải null khi kind là system hoặc unknown")
		}
	default:
		out = append(out, fmt.Sprintf("actor.kind ngoài miền giá trị: %q", a.Kind))
	}
	if a.Label == "" {
		out = append(out, "thiếu actor.label")
	}
	return out
}

func isJSONObject(raw json.RawMessage) bool {
	trimmed := bytes.TrimSpace(raw)
	if len(trimmed) == 0 || trimmed[0] != '{' {
		return false
	}
	return json.Valid(trimmed)
}

// wireEnvelope là dạng JSON trên đường truyền.
type wireEnvelope struct {
	EventID       string          `json:"event_id"`
	EventName     string          `json:"event_name"`
	EventVersion  int             `json:"event_version"`
	OccurredAt    string          `json:"occurred_at"`
	AggregateType string          `json:"aggregate_type"`
	AggregateID   string          `json:"aggregate_id"`
	Actor         Actor           `json:"actor"`
	RequestID     *string         `json:"request_id"`
	Payload       json.RawMessage `json:"payload"`
}

// MarshalJSON tuần tự hoá sau khi kiểm hợp lệ: bên phát không gửi được vỏ sai.
func (e Envelope) MarshalJSON() ([]byte, error) {
	if err := e.Validate(); err != nil {
		return nil, err
	}
	return json.Marshal(wireEnvelope{
		EventID:       e.EventID,
		EventName:     e.EventName,
		EventVersion:  e.EventVersion,
		OccurredAt:    e.OccurredAt.Format(timestampLayout),
		AggregateType: e.AggregateType,
		AggregateID:   e.AggregateID,
		Actor:         e.Actor,
		RequestID:     e.RequestID,
		Payload:       e.Payload,
	})
}

// UnmarshalJSON đọc vỏ, bỏ qua trường lạ, rồi kiểm hợp lệ.
func (e *Envelope) UnmarshalJSON(data []byte) error {
	var w wireEnvelope
	if err := json.Unmarshal(data, &w); err != nil {
		return fmt.Errorf("%w: %v", ErrInvalidEnvelope, err)
	}
	occurred, err := time.Parse(time.RFC3339Nano, w.OccurredAt)
	if err != nil {
		return fmt.Errorf("%w: occurred_at %q: %v", ErrInvalidEnvelope, w.OccurredAt, err)
	}
	out := Envelope{
		EventID:       w.EventID,
		EventName:     w.EventName,
		EventVersion:  w.EventVersion,
		OccurredAt:    occurred,
		AggregateType: w.AggregateType,
		AggregateID:   w.AggregateID,
		Actor:         w.Actor,
		RequestID:     w.RequestID,
		Payload:       w.Payload,
	}
	if err := out.Validate(); err != nil {
		return err
	}
	*e = out
	return nil
}

// Prefix trả tiền tố tên sự kiện (phần trước dấu chấm), dùng chọn topic.
func (e Envelope) Prefix() string {
	p, _, _ := strings.Cut(e.EventName, ".")
	return p
}
