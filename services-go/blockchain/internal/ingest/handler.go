// Package ingest tiêu thụ audit.entry_recorded từ topic gddd.domain.audit (docs/09 mục 9.5 "Đường
// ghi duy nhất"): ghi blockchain.audit_log và, khi sự kiện mang ledger_record, nối
// transaction_hash_chain trong cùng một giao dịch, kèm dấu thời gian TSA RFC 3161 của mắt chuỗi khi TSA
// phản hồi được. TSA ngừng thì audit_log và mắt chuỗi vẫn ghi ngay, mắt chuỗi không kèm token riêng;
// thời điểm được chứng nhận bằng dấu mức lô trên merkle_root (docs/05 mục 5.17 dòng "TSA không phản
// hồi — mắt chuỗi băm nội bộ", task T2.C11, CC-193). Không có nhánh nào giữ sự kiện chờ TSA.
//
// Lỗi hạ tầng (CSDL) không đẩy sự kiện vào dead letter: handler thử lại không giới hạn số lần
// với giãn cách tăng dần, sự kiện nằm chờ trong Kafka (và trong outbox của service nguồn), nghiệp vụ
// của service nguồn không bị chặn. Chỉ sự kiện vi phạm hợp đồng mới vào dead letter.
package ingest

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

// EventName là sự kiện được tiêu thụ. Topic gddd.domain.audit còn mang sự kiện khác (kể cả
// audit.anchor_confirmed do chính service phát); các sự kiện đó được bỏ qua.
const EventName = "audit.entry_recorded"

// Topic là topic của EventName.
var Topic = kafka.TopicForEvent(EventName)

// sourceServiceUnknown ghi vào audit_log.source_service khi sự kiện không mang source_service.
// CẦN CHỐT: T2.3-AUDIT-SOURCE-SERVICE — source_service tuỳ chọn trong audit.entry_recorded v1 (T2.C2)
// để bên phát cũ vẫn hợp lệ; vắng mặt thì ghi "unknown" theo mô tả của schema.
const sourceServiceUnknown = "unknown"

// Store là phần store mà handler dùng.
type Store interface {
	RecordAudit(ctx context.Context, row canon.AuditRow, entry *store.ChainEntry, layers []ledger.Layer) (store.AuditOutcome, error)
	FindChain(ctx context.Context, rt ledger.RecordType, id string) (*store.ChainRow, error)
}

// LinkStamper lấy dấu thời gian riêng cho mắt chuỗi; nil khi TSA ngừng (tsa.LinkStamper).
type LinkStamper interface {
	TryStamp(ctx context.Context, digest []byte) (*tsa.Stamp, error)
}

// Handler xử lý audit.entry_recorded.
type Handler struct {
	Store     Store
	TSA       LinkStamper
	Layers    []ledger.Layer
	Immediate map[ledger.RecordType]bool
	Pepper    []byte
	// Backoff trả giãn cách trước lần thử lại thứ n (n >= 1).
	Backoff func(attempt int) time.Duration
	Logger  *slog.Logger
}

// Handle là kafka.Handler.
func (h *Handler) Handle(ctx context.Context, env kafka.Envelope) error {
	if env.EventName != EventName {
		return nil
	}
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("audit.entry_recorded phiên bản %d chưa hỗ trợ", env.EventVersion))
	}
	row, entry, err := h.build(env)
	if err != nil {
		return retry.Permanent(err)
	}
	for attempt := 1; ; attempt++ {
		err := h.once(ctx, row, entry)
		if err == nil || retry.IsPermanent(err) {
			return err
		}
		if ctx.Err() != nil {
			return ctx.Err()
		}
		h.Logger.WarnContext(ctx, "ghi sự kiện kiểm toán chưa được, sẽ thử lại (không bỏ sự kiện)",
			slog.String("event_id", env.EventID), slog.Int("attempt", attempt), slog.String("error", err.Error()))
		if err := retry.Wait(ctx, h.Backoff, attempt); err != nil {
			return err
		}
	}
}

func (h *Handler) once(ctx context.Context, row canon.AuditRow, entry *store.ChainEntry) error {
	if entry != nil && entry.TSA == nil {
		existing, err := h.Store.FindChain(ctx, entry.RecordType, entry.RecordID)
		if err != nil {
			return err
		}
		if existing == nil {
			stamp, cause := h.TSA.TryStamp(ctx, entry.RecordHash)
			if err := ctx.Err(); err != nil {
				return err
			}
			if cause != nil {
				lvl := slog.LevelWarn
				if errors.Is(cause, tsa.ErrInvalidResponse) {
					lvl = slog.LevelError // phản hồi không qua kiểm: không dùng token
				}
				h.Logger.Log(ctx, lvl, "TSA chưa cấp dấu cho mắt chuỗi: ghi ngay không kèm dấu riêng, chờ dấu mức lô",
					slog.String("record_type", string(entry.RecordType)), slog.String("error", cause.Error()))
			}
			entry.TSA = stamp
		}
	}
	out, err := h.Store.RecordAudit(ctx, row, entry, h.Layers)
	if err != nil {
		if store.IsDataError(err) {
			return retry.Permanent(err)
		}
		return err
	}
	if out.HashConflict {
		// Sự cố toàn vẹn (docs/09 mục 9.10): không tự hoà giải, không nối chuỗi lần hai.
		h.Logger.ErrorContext(ctx, "bản ghi ghi mốc đã có trong chuỗi với record_hash khác",
			slog.String("record_type", string(entry.RecordType)), slog.String("record_id", entry.RecordID),
			slog.String("audit_log_id", row.ID))
	}
	return nil
}

// build dựng dòng audit_log và mắt chuỗi từ sự kiện. Lỗi trả về là lỗi hợp đồng (không thử lại).
func (h *Handler) build(env kafka.Envelope) (canon.AuditRow, *store.ChainEntry, error) {
	if err := env.Validate(); err != nil {
		return canon.AuditRow{}, nil, err
	}
	if env.AggregateType != "audit_log" || !uuidRe.MatchString(env.AggregateID) {
		return canon.AuditRow{}, nil, errors.New("aggregate phải là audit_log với aggregate_id UUID")
	}
	p, recordHash, err := ParsePayload(env.Payload)
	if err != nil {
		return canon.AuditRow{}, nil, fmt.Errorf("payload audit.entry_recorded: %w", err)
	}
	mode := ledger.Mode(p.AnchorMode)
	var entry *store.ChainEntry
	var ledgerType, ledgerID *string
	if lr := p.LedgerRecord; lr != nil {
		rt := ledger.RecordType(lr.RecordType)
		if h.Immediate[rt] {
			mode = ledger.ModeImmediate // anchor_immediate: chỉ nâng lên tức thời, không bao giờ hạ
		}
		entry = &store.ChainEntry{RecordType: rt, RecordID: lr.RecordID, SourceTable: lr.SourceTable,
			RecordHash: recordHash, CanonVersion: 1, OccurredAt: env.OccurredAt}
		if env.Actor.Kind == kafka.ActorOfficer && env.Actor.ID != nil {
			ref := canon.DecidedByRef(h.Pepper, *env.Actor.ID)
			entry.DecidedByRef = &ref
		}
		// Từ T2.3b bản ghi ghi mốc nằm ở cột audit_log.ledger_record_type, ledger_record_id (db/blockchain
		// V003), không còn gắn vào details.
		ledgerType, ledgerID = &lr.RecordType, &lr.RecordID
	}
	details, err := canon.Normalize(p.Details)
	if err != nil {
		return canon.AuditRow{}, nil, err
	}
	eventID := env.EventID
	source := sourceServiceUnknown
	if p.SourceService != nil {
		source = *p.SourceService
	}
	row := canon.AuditRow{
		ID: env.AggregateID, OccurredAt: env.OccurredAt, Category: p.Category, ActionCode: p.ActionCode,
		ActionLabel: p.ActionLabel, ActorKind: string(env.Actor.Kind), ActorLabel: env.Actor.Label,
		ActorRoleCode: p.ActorRoleCode, TargetType: p.TargetType, TargetID: p.TargetID, TargetLabel: p.TargetLabel,
		Result: p.Result, AdminUnitCode: p.AdminUnitCode, ClientIP: p.ClientIP, UserAgent: p.UserAgent,
		SessionID: p.SessionID, RequestID: env.RequestID, SourceService: source,
		SourceEventID: &eventID, Details: details, IsSensitive: p.IsSensitive, AnchorMode: string(mode),
		LedgerRecordType: ledgerType, LedgerRecordID: ledgerID,
	}
	switch env.Actor.Kind {
	case kafka.ActorOfficer:
		row.ActorOfficerID = env.Actor.ID
	case kafka.ActorCitizen:
		row.ActorCitizenID = env.Actor.ID
	}
	return row, entry, nil
}
