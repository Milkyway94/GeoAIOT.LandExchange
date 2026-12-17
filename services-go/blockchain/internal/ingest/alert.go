package ingest

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"strings"
	"time"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// AlertEventName là sự kiện cảnh báo bảo mật; blockchain-service là bên tiêu thụ thứ hai (contracts/events
// catalog, T2.C3): mỗi cảnh báo thành một dòng audit_log action_code = security.alert.<alert_code>.
const AlertEventName = "security.alert_raised"

// alertEventVersion là phiên bản đang dùng (catalog_version 2, không còn v1).
const alertEventVersion = 2

// AlertTopic là topic của AlertEventName (gddd.domain.security; topic này còn mang
// security.session_revoked, sự kiện đó được bỏ qua).
var AlertTopic = kafka.TopicForEvent(AlertEventName)

// Nhóm và kết quả của dòng cảnh báo (docs/09 mục 9.5, bảng danh mục mã cảnh báo, task T2.C5, đề xuất
// của tài liệu). Mọi dòng cảnh báo có result needs_review (chờ người xem, không đếm vào
// failed_login_count). Mã ngoài danh mục dùng alertDefaultCategory.
const (
	alertDefaultCategory = "auth"
	alertResult          = "needs_review"
)

// AlertSpec là một dòng của bảng danh mục mã cảnh báo (docs/09 mục 9.5, đề xuất của tài liệu).
type AlertSpec struct {
	Title    string
	Detail   string
	Severity string
	Producer string
	// Category, Result: audit_log.category và audit_log.result của dòng cảnh báo (T2.C5).
	Category string
	Result   string
}

// AlertCatalog là bảng danh mục mã cảnh báo của docs/09 mục 9.5. Title là cột "Nhãn"; Detail là nguyên
// văn cột "Khi nào".
var AlertCatalog = map[string]AlertSpec{
	"verification_code_scanning": {Title: "Dò quét mã xác minh", Detail: "Dò quét trang tra mã xác minh (QT-VC5)",
		Severity: "warning", Producer: "blockchain-service", Category: "data_access", Result: alertResult},
	"ip_out_of_range": {Title: "Dùng token từ địa chỉ ngoài dải mạng cơ quan",
		Detail: "Token cán bộ dùng từ địa chỉ ngoài dải mạng cơ quan", Severity: "warning", Producer: "identity-service",
		Category: "auth", Result: alertResult},
	"second_factor_reset": {Title: "Đặt lại yếu tố xác thực thứ hai",
		Detail: "Quản trị hệ thống đặt lại yếu tố thứ hai của một cán bộ", Severity: "info", Producer: "identity-service",
		Category: "auth", Result: alertResult},
	// Ba mã của integration-gateway (docs/04 QT-IL3, QT-IL9, QT-F6), thêm vào danh mục ở task T3.C2 (đề xuất).
	"integration_verbose_logging_enabled": {Title: "Bật ghi nội dung thông điệp đầu nối",
		Detail: "Bật cửa sổ ghi nội dung thông điệp của một đầu nối (QT-IL3, QT-IL9)", Severity: "warning",
		Producer: "integration-gateway", Category: "config_change", Result: alertResult},
	"integration_verbose_logging_disabled": {Title: "Tắt ghi nội dung thông điệp đầu nối",
		Detail: "Tắt cửa sổ ghi nội dung thông điệp, bằng tay hoặc hết hạn (QT-IL3, QT-IL9)", Severity: "info",
		Producer: "integration-gateway", Category: "config_change", Result: alertResult},
	"webhook_signature_invalid": {Title: "Webhook có chữ ký không hợp lệ",
		Detail: "Webhook nhận vào có chữ ký sai (QT-F6, QT-IL9)", Severity: "warning", Producer: "integration-gateway",
		Category: "integration", Result: alertResult},
	// Lô lạ trên hợp đồng ghi mốc (docs/09 mục 9.5, thêm ở task T5.C1, đề xuất); bên phát là chính service này.
	"ledger_unknown_anchor": {Title: "Lô trên hợp đồng ghi mốc không có bản ghi tại sàn",
		Detail: "Đối chiếu ngược hợp đồng ghi mốc thấy một lô có trên hợp đồng (anchorCount, anchorGroupIdAt) mà " +
			"không có dòng blockchain_anchor cùng network, anchor_group_id: có tài khoản khác ghi lên hợp đồng, " +
			"xử lý như sự cố an toàn thông tin theo mục 9.10", Severity: "critical", Producer: "blockchain-service",
		Category: "integration", Result: alertResult},
}

// SpecOf trả dòng danh mục của alert_code. Mã chưa có trong danh mục vẫn được ghi (không bỏ một cảnh
// báo bảo mật) với nhãn "Cảnh báo bảo mật chưa có trong danh mục: <alert_code>", mức warning,
// category auth, result needs_review và bên phát unknown (docs/09 mục 9.5, "Mã ngoài danh mục").
func SpecOf(code string) (AlertSpec, bool) {
	if s, ok := AlertCatalog[code]; ok {
		return s, true
	}
	return AlertSpec{Title: "Cảnh báo bảo mật chưa có trong danh mục: " + code, Severity: "warning",
		Producer: sourceServiceUnknown, Category: alertDefaultCategory, Result: alertResult}, false
}

// AlertStore là phần store handler cảnh báo dùng.
type AlertStore interface {
	RecordAudit(ctx context.Context, row canon.AuditRow, entry *store.ChainEntry, layers []ledger.Layer) (store.AuditOutcome, error)
}

// AlertHandler xử lý security.alert_raised v2.
type AlertHandler struct {
	Store   AlertStore
	Backoff func(attempt int) time.Duration
	Logger  *slog.Logger
}

type alertPayload struct {
	AlertCode    string          `json:"alert_code"`
	ActorLabel   string          `json:"actor_label"`
	ClientIPHash *string         `json:"client_ip_hash"`
	Details      json.RawMessage `json:"details"`
	// AdminUnitCode tuỳ chọn (thêm ở T2.C5, tương thích ngược trong v2): vắng hoặc null là không gắn địa bàn.
	AdminUnitCode *string `json:"admin_unit_code"`
}

// Handle là kafka.Handler. Lỗi hạ tầng thử lại mãi như audit.entry_recorded; lỗi hợp đồng vào dead letter.
func (h *AlertHandler) Handle(ctx context.Context, env kafka.Envelope) error {
	if env.EventName != AlertEventName {
		return nil
	}
	if env.EventVersion != alertEventVersion {
		return retry.Permanent(fmt.Errorf("security.alert_raised phiên bản %d chưa hỗ trợ", env.EventVersion))
	}
	row, err := BuildAlertRow(env)
	if err != nil {
		return retry.Permanent(err)
	}
	if code := strings.TrimPrefix(row.ActionCode, store.AlertActionPrefix); !knownAlert(code) {
		// Vẫn ghi (docs/09 mục 9.5); nhật ký kỹ thuật mức cảnh báo để bổ sung danh mục.
		h.Logger.WarnContext(ctx, "mã cảnh báo bảo mật chưa có trong danh mục, vẫn ghi với nhãn chung",
			slog.String("event_id", env.EventID), slog.String("alert_code", code))
	}
	for attempt := 1; ; attempt++ {
		_, err := h.Store.RecordAudit(ctx, row, nil, nil)
		if err == nil {
			return nil
		}
		if store.IsDataError(err) {
			return retry.Permanent(err)
		}
		if ctx.Err() != nil {
			return ctx.Err()
		}
		h.Logger.WarnContext(ctx, "ghi cảnh báo bảo mật chưa được, sẽ thử lại (không bỏ sự kiện)",
			slog.String("event_id", env.EventID), slog.Int("attempt", attempt), slog.String("error", err.Error()))
		if err := retry.Wait(ctx, h.Backoff, attempt); err != nil {
			return err
		}
	}
}

func parseAlert(raw json.RawMessage) (alertPayload, error) {
	var keys map[string]json.RawMessage
	if err := json.Unmarshal(raw, &keys); err != nil {
		return alertPayload{}, fmt.Errorf("payload không phải đối tượng JSON: %w", err)
	}
	var problems []string
	for _, k := range []string{"alert_code", "actor_label", "client_ip_hash", "details"} {
		if _, ok := keys[k]; !ok {
			problems = append(problems, "thiếu "+k)
		}
	}
	if len(problems) > 0 {
		return alertPayload{}, errors.New(strings.Join(problems, "; "))
	}
	var p alertPayload
	if err := json.Unmarshal(raw, &p); err != nil {
		return alertPayload{}, fmt.Errorf("payload sai kiểu: %w", err)
	}
	if !identRe.MatchString(p.AlertCode) {
		problems = append(problems, "alert_code phải dạng [a-z][a-z0-9_]* để ghép action_code")
	}
	if strings.TrimSpace(p.ActorLabel) == "" {
		problems = append(problems, "actor_label rỗng")
	}
	if p.ClientIPHash != nil && !hashRe.MatchString(*p.ClientIPHash) {
		problems = append(problems, "client_ip_hash phải là 64 ký tự hex thường")
	}
	if !bytes.HasPrefix(bytes.TrimSpace(p.Details), []byte("{")) {
		problems = append(problems, "details phải là đối tượng")
	}
	if p.AdminUnitCode != nil && strings.TrimSpace(*p.AdminUnitCode) == "" {
		problems = append(problems, "admin_unit_code rỗng (vắng hoặc null khi không gắn địa bàn)")
	}
	if len(problems) > 0 {
		return alertPayload{}, errors.New(strings.Join(problems, "; "))
	}
	return p, nil
}

// BuildAlertRow dựng dòng audit_log từ security.alert_raised v2. id = event_id (một sự kiện một dòng,
// khử trùng theo source_event_id); aggregate_id (bản ghi kiểm toán đi kèm của bên phát) ghi ở
// details.related_audit_log_id. Không có IP dạng rõ: client_ip trống, client_ip_hash ở details.
// admin_unit_code lấy từ payload (tuỳ chọn, T2.C5); vắng thì chỉ người xem toàn thành phố thấy.
func BuildAlertRow(env kafka.Envelope) (canon.AuditRow, error) {
	if err := env.Validate(); err != nil {
		return canon.AuditRow{}, err
	}
	if env.AggregateType != "audit_log" || !uuidRe.MatchString(env.AggregateID) || !uuidRe.MatchString(env.EventID) {
		return canon.AuditRow{}, errors.New("aggregate phải là audit_log, aggregate_id và event_id là UUID")
	}
	p, err := parseAlert(env.Payload)
	if err != nil {
		return canon.AuditRow{}, fmt.Errorf("payload security.alert_raised: %w", err)
	}
	spec, _ := SpecOf(p.AlertCode)
	details, err := json.Marshal(map[string]any{"severity": spec.Severity, "client_ip_hash": p.ClientIPHash,
		"related_audit_log_id": env.AggregateID, "alert": p.Details})
	if err != nil {
		return canon.AuditRow{}, err
	}
	if details, err = canon.Normalize(details); err != nil {
		return canon.AuditRow{}, err
	}
	eventID := env.EventID
	row := canon.AuditRow{ID: env.EventID, OccurredAt: env.OccurredAt, Category: spec.Category,
		ActionCode: store.AlertActionPrefix + p.AlertCode, ActionLabel: spec.Title, ActorKind: string(env.Actor.Kind),
		ActorLabel: p.ActorLabel, Result: spec.Result, RequestID: env.RequestID, SourceService: spec.Producer,
		SourceEventID: &eventID, Details: details, AnchorMode: string(ledger.ModeBatch), AdminUnitCode: p.AdminUnitCode}
	switch env.Actor.Kind {
	case kafka.ActorOfficer:
		row.ActorOfficerID = env.Actor.ID
	case kafka.ActorCitizen:
		row.ActorCitizenID = env.Actor.ID
	}
	return row, nil
}

func knownAlert(code string) bool {
	_, ok := AlertCatalog[code]
	return ok
}

// Route chuyển sự kiện tới handler theo event_name; sự kiện khác trên các topic đã đăng ký được bỏ qua.
func Route(handlers map[string]kafka.Handler) kafka.Handler {
	return func(ctx context.Context, env kafka.Envelope) error {
		if h, ok := handlers[env.EventName]; ok {
			return h(ctx, env)
		}
		return nil
	}
}
