// Package outbox dựng sự kiện notification-service phát qua hộp thư ra notification.outbox_event
// (db/notification V001) và job phát lên Kafka theo libs/go/kafka. Hiện chỉ phát
// audit.entry_recorded (catalog.yaml: producers gồm notification-service) cho phát hành và thu hồi
// phiên bản mẫu thông báo (QT-TP5: ghi cả người soạn và người phát hành).
//
// Không có cờ nào bỏ qua việc phát hay ghi mốc (CLAUDE.md ràng buộc 6): bản ghi kiểm toán ghi
// trong cùng giao dịch với hành động; Kafka không khả dụng thì sự kiện nằm chờ trong hộp thư ra.
package outbox

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/otel/propagation"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/requestid"
)

// AuditEntryRecorded là tên sự kiện kiểm toán (catalog.yaml).
const AuditEntryRecorded = "audit.entry_recorded"

// SourceService là giá trị source_service của audit.entry_recorded.
const SourceService = "notification-service"

// Event là một dòng notification.outbox_event.
type Event struct {
	ID            string
	EventName     string
	EventVersion  int
	AggregateType string
	AggregateID   string
	OccurredAt    time.Time
	ActorKind     string
	ActorID       *string
	ActorLabel    string
	RequestID     *string
	Traceparent   *string
	Payload       json.RawMessage
}

// Officer là cán bộ thực hiện hành động (envelope.actor kind = officer).
type Officer struct {
	ID        string
	Label     string
	RoleCode  string
	SessionID string
}

// Audit là một bản ghi kiểm toán do cán bộ gây ra. Category thuộc enum audit_action_category;
// Details không chứa dữ liệu cá nhân dạng rõ.
type Audit struct {
	Category    string
	ActionCode  string
	ActionLabel string
	TargetType  string
	TargetID    string // uuid
	TargetLabel string
	Details     map[string]any
}

func optString(s string) any {
	if s == "" {
		return nil
	}
	return s
}

func newID() string {
	id, err := uuid.NewV7()
	if err != nil {
		return uuid.NewString()
	}
	return id.String()
}

// NewOfficerAudit dựng audit.entry_recorded, anchor_mode batch, ledger_record null (mẫu thông báo
// không thuộc danh sách ledger_record_type; blockchain-service vẫn gom lô Merkle và ghi mốc mọi
// bản ghi kiểm toán).
func NewOfficerAudit(ctx context.Context, by Officer, a Audit, at time.Time) (Event, error) {
	if by.ID == "" || by.Label == "" || a.Category == "" || a.ActionCode == "" {
		return Event{}, errors.New("audit.entry_recorded thiếu tác nhân, category hoặc action_code")
	}
	details := a.Details
	if details == nil {
		details = map[string]any{}
	}
	raw, err := json.Marshal(map[string]any{
		"category": a.Category, "action_code": a.ActionCode, "action_label": a.ActionLabel,
		"actor_role_code": optString(by.RoleCode), "target_type": optString(a.TargetType),
		"target_id": optString(a.TargetID), "target_label": optString(a.TargetLabel), "result": "success",
		"admin_unit_code": nil,
		// CẦN CHỐT: EV-03 — địa chỉ IP là dữ liệu cá nhân; chưa ghi (cùng integration-gateway).
		"client_ip": nil, "user_agent": nil, "session_id": optString(by.SessionID),
		"details": details, "is_sensitive": false, "anchor_mode": "batch", "ledger_record": nil,
		"source_service": SourceService,
	})
	if err != nil {
		return Event{}, fmt.Errorf("tuần tự hoá audit.entry_recorded: %w", err)
	}
	id := by.ID
	e := Event{ID: newID(), EventName: AuditEntryRecorded, EventVersion: 1, AggregateType: "audit_log",
		AggregateID: newID(), OccurredAt: at, ActorKind: "officer", ActorID: &id, ActorLabel: by.Label, Payload: raw}
	if rid := requestid.From(ctx); rid != "" {
		e.RequestID = &rid
	}
	carrier := propagation.MapCarrier{}
	propagation.TraceContext{}.Inject(ctx, carrier)
	if tp := carrier.Get("traceparent"); tp != "" {
		e.Traceparent = &tp
	}
	return e, nil
}

// PartitionKey trả khoá phân vùng Kafka theo catalog.yaml.
func PartitionKey(e Event) (string, error) {
	if e.EventName == AuditEntryRecorded {
		return e.AggregateID, nil // envelope.aggregate_id
	}
	return "", fmt.Errorf("sự kiện %q không thuộc danh mục phát của notification-service", e.EventName)
}

// ToEnvelope đổi một dòng hộp thư ra thành vỏ sự kiện (event_id = outbox_event.id).
func ToEnvelope(e Event) kafka.Envelope {
	return kafka.Envelope{EventID: e.ID, EventName: e.EventName, EventVersion: e.EventVersion, OccurredAt: e.OccurredAt,
		AggregateType: e.AggregateType, AggregateID: e.AggregateID,
		Actor:     kafka.Actor{Kind: kafka.ActorKind(e.ActorKind), ID: e.ActorID, Label: e.ActorLabel},
		RequestID: e.RequestID, Payload: e.Payload}
}

// Store là phần store mà Relay dùng.
type Store interface {
	RelayBatch(ctx context.Context, limit int, publish func(context.Context, Event) error) (int, error)
}

// Publisher là phần kafka.Producer mà Relay dùng.
type Publisher interface {
	Publish(ctx context.Context, partitionKey string, env kafka.Envelope) error
}

// PublishOne phát một sự kiện, khôi phục ngữ cảnh truy vết từ cột traceparent.
func PublishOne(ctx context.Context, p Publisher, e Event) error {
	key, err := PartitionKey(e)
	if err != nil {
		return err
	}
	if e.Traceparent != nil {
		ctx = propagation.TraceContext{}.Extract(ctx, propagation.MapCarrier{"traceparent": *e.Traceparent})
	}
	if err := p.Publish(ctx, key, ToEnvelope(e)); err != nil {
		return fmt.Errorf("phát %s: %w", e.EventName, err)
	}
	return nil
}

// Relay phát hộp thư ra định kỳ.
type Relay struct {
	Store     Store
	Publisher Publisher
	Interval  time.Duration
	BatchSize int
	Logger    *slog.Logger
}

// RunOnce phát đến khi hết sự kiện hoặc gặp lỗi phát.
func (r *Relay) RunOnce(ctx context.Context) (int, error) {
	total := 0
	for {
		n, err := r.Store.RelayBatch(ctx, r.BatchSize, func(ctx context.Context, e Event) error {
			return PublishOne(ctx, r.Publisher, e)
		})
		total += n
		if err != nil || n < r.BatchSize {
			return total, err
		}
	}
}

// Run chạy đến khi ctx huỷ.
func (r *Relay) Run(ctx context.Context) error {
	t := time.NewTicker(r.Interval)
	defer t.Stop()
	for {
		if _, err := r.RunOnce(ctx); err != nil && ctx.Err() == nil {
			r.Logger.ErrorContext(ctx, "phát hộp thư ra lỗi", slog.String("error", err.Error()))
		}
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}
