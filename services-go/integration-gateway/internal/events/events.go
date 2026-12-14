// Package events dựng sự kiện integration-gateway phát qua hộp thư ra
// land_parcel.integration_outbox_event, khớp contracts/events/catalog.yaml và schema từng sự
// kiện. Tác nhân của mọi sự kiện do service tự sinh là system (actor.id null).
package events

import (
	"context"
	"encoding/json"
	"fmt"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/otel/propagation"

	"gddd-cantho/libs/go/requestid"
)

// Tên sự kiện do integration-gateway phát (catalog.yaml, producers: [integration-gateway]).
const (
	SyncStarted         = "sync.started"
	SyncCompleted       = "sync.completed"
	SyncFailed          = "sync.failed"
	SyncErrorQueued     = "sync.error_queued"
	SyncErrorResolved   = "sync.error_resolved"
	IntegrationDegraded = "integration.degraded"
	AuditEntryRecorded  = "audit.entry_recorded"
)

// ActorLabel là nhãn tác nhân system của service.
const ActorLabel = "integration-gateway"

// Outbox là một dòng integration_outbox_event.
type Outbox struct {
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

// NewID sinh UUID v7 chữ thường (ADR-009, ADR-012).
func NewID() string {
	id, err := uuid.NewV7()
	if err != nil {
		return uuid.NewString()
	}
	return id.String()
}

func newOutbox(ctx context.Context, name, aggType, aggID string, at time.Time, payload any) (Outbox, error) {
	raw, err := json.Marshal(payload)
	if err != nil {
		return Outbox{}, fmt.Errorf("tuần tự hoá payload %s: %w", name, err)
	}
	o := Outbox{
		ID: NewID(), EventName: name, EventVersion: 1, AggregateType: aggType, AggregateID: aggID,
		OccurredAt: at, ActorKind: "system", ActorLabel: ActorLabel, Payload: raw,
	}
	if id := requestid.From(ctx); id != "" {
		o.RequestID = &id
	}
	carrier := propagation.MapCarrier{}
	propagation.TraceContext{}.Inject(ctx, carrier)
	if tp := carrier.Get("traceparent"); tp != "" {
		o.Traceparent = &tp
	}
	return o, nil
}

// NewSyncStarted dựng sync.started.
func NewSyncStarted(ctx context.Context, jobID, endpoint, jobType string, at time.Time) (Outbox, error) {
	return newOutbox(ctx, SyncStarted, "sync_job", jobID, at, map[string]any{
		"sync_job_id": jobID, "endpoint_code": endpoint, "job_type": jobType,
	})
}

// NewSyncCompleted dựng sync.completed. status thuộc enum sync_job_status.
func NewSyncCompleted(ctx context.Context, jobID, status string, read, errCount int, at time.Time) (Outbox, error) {
	return newOutbox(ctx, SyncCompleted, "sync_job", jobID, at, map[string]any{
		"sync_job_id": jobID, "status": status, "records_read": read, "records_error": errCount,
	})
}

// NewSyncFailed dựng sync.failed. summary không chứa dữ liệu cá nhân.
func NewSyncFailed(ctx context.Context, jobID, endpoint, summary string, at time.Time) (Outbox, error) {
	var s any
	if summary != "" {
		s = summary
	}
	return newOutbox(ctx, SyncFailed, "sync_job", jobID, at, map[string]any{
		"sync_job_id": jobID, "endpoint_code": endpoint, "error_summary": s,
	})
}

// NewSyncErrorQueued dựng sync.error_queued. Chỉ mang khoá, không mang giá trị đối chiếu.
func NewSyncErrorQueued(ctx context.Context, errorID, code, parcelID string, occurrences int, at time.Time) (Outbox, error) {
	var pid any
	if parcelID != "" {
		pid = parcelID
	}
	return newOutbox(ctx, SyncErrorQueued, "sync_error_queue", errorID, at, map[string]any{
		"sync_error_id": errorID, "error_code": code, "parcel_id": pid, "occurrence_count": occurrences,
	})
}

// SyncErrorResolution là quyết định của cán bộ trên một lỗi đồng bộ, mang sang land-parcel-service
// qua sync.error_resolved (QT-I6). Không mang giá trị đối chiếu (dữ liệu cá nhân).
type SyncErrorResolution struct {
	SyncErrorID  string
	ParcelID     string // rỗng thì null
	IlisParcelID string // rỗng thì null
	Action       string // resolution_action (chk_seq_action)
	// AdminUnitCode là đơn vị cán bộ chọn khi Action = select_admin_unit; rỗng thì null.
	AdminUnitCode string
	UnlockParcel  bool
}

// NewSyncErrorResolved dựng sync.error_resolved do cán bộ gây ra (envelope.actor kind = officer).
func NewSyncErrorResolved(ctx context.Context, by Officer, r SyncErrorResolution, at time.Time) (Outbox, error) {
	if by.ID == "" || by.Label == "" {
		return Outbox{}, fmt.Errorf("sync.error_resolved thiếu mã hoặc nhãn tác nhân")
	}
	o, err := newOutbox(ctx, SyncErrorResolved, "sync_error_queue", r.SyncErrorID, at, map[string]any{
		"sync_error_id": r.SyncErrorID, "parcel_id": optString(r.ParcelID), "ilis_parcel_id": optString(r.IlisParcelID),
		"resolution_action": r.Action, "admin_unit_code": optString(r.AdminUnitCode), "unlock_parcel": r.UnlockParcel,
	})
	if err != nil {
		return o, err
	}
	id := by.ID
	o.ActorKind, o.ActorID, o.ActorLabel = "officer", &id, by.Label
	return o, nil
}

// NewIntegrationDegraded dựng integration.degraded. aggregate_id là integration_endpoint.code
// (EV-06: khoá text ghi nguyên).
func NewIntegrationDegraded(ctx context.Context, endpoint string, avgLatencyMs *int, circuit string, at time.Time) (Outbox, error) {
	var lat any
	if avgLatencyMs != nil {
		lat = *avgLatencyMs
	}
	return newOutbox(ctx, IntegrationDegraded, "integration_endpoint", endpoint, at, map[string]any{
		"endpoint_code": endpoint, "avg_latency_ms": lat, "circuit_state": circuit,
	})
}

// Audit là nội dung một bản ghi kiểm toán gửi blockchain-service qua audit.entry_recorded
// (docs/13 mục 13.2). Không có trường nào bỏ được việc ghi mốc; với hành động của service này
// (category integration) ledger_record là null vì không thuộc danh sách bắt buộc ghi mốc
// (ledger_record_type, docs/09 mục 9.6). Quyết định xử lý lỗi của cán bộ
// (sync_error_resolution) dùng NewOfficerAuditEntry kèm LedgerRecord (task T2.10).
type Audit struct {
	ActionCode    string
	ActionLabel   string
	TargetType    string
	TargetID      string // uuid hoặc rỗng
	TargetLabel   string
	Result        string // enum audit_result
	AdminUnitCode string
	Details       map[string]any // không chứa dữ liệu cá nhân dạng rõ
	IsSensitive   bool
}

// NewAuditEntry dựng audit.entry_recorded, category integration, anchor_mode batch, tác nhân
// system (hành động do service tự sinh).
func NewAuditEntry(ctx context.Context, a Audit, at time.Time) (Outbox, error) {
	return newAudit(ctx, nil, a, at, "")
}

// NewSystemAuditEntry dựng audit.entry_recorded tác nhân system với category chỉ định (enum audit_action_category),
// ví dụ config_change khi hệ thống tự tắt cửa sổ ghi tạm hết hạn (docs/04 QT-IL2, QT-IL3).
func NewSystemAuditEntry(ctx context.Context, category string, a Audit, at time.Time) (Outbox, error) {
	if category == "" {
		return Outbox{}, fmt.Errorf("audit.entry_recorded thiếu category")
	}
	return newAudit(ctx, nil, a, at, category)
}

// Officer là cán bộ thực hiện hành động qua API quản trị (envelope.actor kind = officer).
type Officer struct {
	ID       string // identity.officer.id
	Label    string // nhãn hiển thị, không rỗng
	RoleCode string // vai trò lúc thao tác (audit_log.actor_role_code); rỗng thì null
	// SessionID là sid của token realm cán bộ (audit_log.session_id); rỗng thì null.
	SessionID string
}

// LedgerRecord là bản ghi phải ghi mốc (docs/09 mục 9.6). RecordType thuộc enum
// ledger_record_type; RecordHash là sha256 hex của bản tuần tự hoá chuẩn.
type LedgerRecord struct {
	RecordType  string
	RecordID    string
	SourceTable string
	RecordHash  string
}

// OfficerAudit là bản ghi kiểm toán của một hành động cán bộ. Category thuộc enum
// audit_action_category. Ledger khác nil với hành động thuộc danh sách bắt buộc ghi mốc; không
// có trường hay cờ nào bỏ được việc ghi mốc (CLAUDE.md ràng buộc 6).
type OfficerAudit struct {
	Audit
	Category string
	Ledger   *LedgerRecord
	// AuditLogID là id dòng nhật ký (aggregate_id của audit.entry_recorded = blockchain.audit_log.id)
	// do bên gọi sinh trước để ghi cùng câu với quyết định (docs/04 QT-I9); rỗng thì sinh mới.
	AuditLogID string
}

// NewOfficerAuditEntry dựng audit.entry_recorded do cán bộ gây ra, anchor_mode batch.
func NewOfficerAuditEntry(ctx context.Context, by Officer, a OfficerAudit, at time.Time) (Outbox, error) {
	if by.ID == "" || by.Label == "" {
		return Outbox{}, fmt.Errorf("audit.entry_recorded của cán bộ thiếu mã hoặc nhãn tác nhân")
	}
	if a.Category == "" {
		return Outbox{}, fmt.Errorf("audit.entry_recorded thiếu category")
	}
	return newAudit(ctx, &auditActor{officer: by, category: a.Category, ledger: a.Ledger, auditLogID: a.AuditLogID}, a.Audit, at, "")
}

type auditActor struct {
	officer    Officer
	category   string
	ledger     *LedgerRecord
	auditLogID string
}

func optString(s string) any {
	if s == "" {
		return nil
	}
	return s
}

func newAudit(ctx context.Context, by *auditActor, a Audit, at time.Time, systemCategory string) (Outbox, error) {
	details := a.Details
	if details == nil {
		details = map[string]any{}
	}
	if systemCategory == "" {
		systemCategory = "integration"
	}
	payload := map[string]any{
		"category":        systemCategory,
		"action_code":     a.ActionCode,
		"action_label":    a.ActionLabel,
		"actor_role_code": nil,
		"target_type":     optString(a.TargetType),
		"target_id":       optString(a.TargetID),
		"target_label":    optString(a.TargetLabel),
		"result":          a.Result,
		"admin_unit_code": optString(a.AdminUnitCode),
		// CẦN CHỐT: EV-03 — địa chỉ IP là dữ liệu cá nhân; chưa ghi.
		"client_ip":     nil,
		"user_agent":    nil,
		"session_id":    nil,
		"details":       details,
		"is_sensitive":  a.IsSensitive,
		"anchor_mode":   "batch",
		"ledger_record": nil,
	}
	if by != nil {
		payload["category"] = by.category
		payload["actor_role_code"] = optString(by.officer.RoleCode)
		payload["session_id"] = optString(by.officer.SessionID)
		if l := by.ledger; l != nil {
			payload["ledger_record"] = map[string]any{"record_type": l.RecordType, "record_id": l.RecordID,
				"source_table": l.SourceTable, "record_hash": l.RecordHash}
		}
	}
	aggID := NewID()
	if by != nil && by.auditLogID != "" {
		aggID = by.auditLogID
	}
	o, err := newOutbox(ctx, AuditEntryRecorded, "audit_log", aggID, at, payload)
	if err != nil || by == nil {
		return o, err
	}
	id := by.officer.ID
	o.ActorKind, o.ActorID, o.ActorLabel = "officer", &id, by.officer.Label
	return o, nil
}

// PartitionKey trả khoá phân vùng Kafka theo partition_key của catalog.yaml.
func PartitionKey(eventName, aggregateID string, payload json.RawMessage) (string, error) {
	field := ""
	switch eventName {
	case SyncStarted, SyncCompleted, SyncFailed:
		field = "sync_job_id"
	case SyncErrorQueued, SyncErrorResolved:
		field = "sync_error_id"
	case IntegrationDegraded:
		field = "endpoint_code"
	case IlisParcelSnapshotSynced:
		field = "ilis_parcel_id"
	case PaymentGatewayResultReceived:
		field = "order_code"
	case TreasuryStatementEntryReceived:
		field = "treasury_ref"
	case NotaryResultReceived, TaxNoticeReceived:
		field = "case_code"
	case SecurityAlertRaised:
		field = "alert_code"
	case AuditEntryRecorded:
		return aggregateID, nil // envelope.aggregate_id
	default:
		return "", fmt.Errorf("sự kiện %q không thuộc danh mục phát của integration-gateway", eventName)
	}
	var m map[string]any
	if err := json.Unmarshal(payload, &m); err != nil {
		return "", fmt.Errorf("đọc payload %s: %w", eventName, err)
	}
	v, ok := m[field].(string)
	if !ok || v == "" {
		return "", fmt.Errorf("payload %s thiếu %s", eventName, field)
	}
	return v, nil
}
