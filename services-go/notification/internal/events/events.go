// Package events tiêu thụ sự kiện nghiệp vụ trên Kafka mà catalog.yaml ghi notification-service
// là bên tiêu thụ, và đổi thành tác vụ gửi thông báo trên RabbitMQ (gddd.tasks).
//
// Phạm vi task T2.4 (đề xuất): ba sự kiện của hồ sơ cần báo cho công dân — case.state_changed,
// case.supplement_requested, case.rejected — chỉ kênh trong ứng dụng. Lý do chỉ in_app:
//   - Sự kiện không mang người nhận; mã công dân của các bên lấy qua gRPC CaseAccessService của
//     transaction-service (chỉ có khoá định danh, không họ tên, không số định danh).
//   - Kênh ngoài (Zalo, SMS, email) cần địa chỉ liên hệ, lựa chọn kênh, chủ đề và đồng ý xử lý dữ
//     liệu (citizen.notification_channels, notification_topics, consent) do identity-service giữ,
//     chưa có gRPC hay sự kiện nào đưa sang (CẦN CHỐT: T2.4-RECIPIENT-CONTACT). Trong ứng dụng
//     không cần địa chỉ và vẫn gửi khi công dân rút đồng ý (docs/09 mục căn cứ xử lý).
//
// Các sự kiện khác trên cùng topic bị bỏ qua. Khử trùng theo event_id, thử lại, dead letter
// gddd.domain.dlt.notification-service do libs/go/kafka.Consumer đảm nhận.
package events

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"time"
	_ "time/tzdata" // image distroless không có dữ liệu múi giờ

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
)

// Topic là topic Kafka của ba sự kiện hồ sơ (catalog.yaml kafka_topic).
var Topic = kafka.TopicForEvent("case.state_changed")

// ErrCaseNotFound là hồ sơ không có: không thử lại.
var ErrCaseNotFound = errors.New("không có hồ sơ")

// CaseRecipients trả mã hồ sơ và mã công dân của các bên (kể cả người tạo hồ sơ).
type CaseRecipients interface {
	Resolve(ctx context.Context, caseID string) (caseCode string, citizenIDs []string, err error)
}

// Handler đổi sự kiện thành tác vụ.
type Handler struct {
	Cases     CaseRecipients
	Publisher dispatch.Publisher
	Logger    *slog.Logger
}

var displayZone = mustZone("Asia/Ho_Chi_Minh")

func mustZone(name string) *time.Location {
	loc, err := time.LoadLocation(name)
	if err != nil {
		panic(err)
	}
	return loc
}

// formatDate hiển thị ngày theo giờ Asia/Ho_Chi_Minh (CLAUDE.md quy ước mã nguồn).
func formatDate(t time.Time) string { return t.In(displayZone).Format("02/01/2006") }

// stateLabels là nhãn hiển thị của enum case_state (docs/03 mục danh mục enum).
var stateLabels = map[string]string{
	"submitted":               "Đã gửi, chờ tiếp nhận",
	"received":                "Đã tiếp nhận",
	"verifying":               "Đang xác thực pháp lý",
	"pending_leader_approval": "Chờ lãnh đạo đơn vị duyệt",
	"published":               "Đang công bố trên sàn",
	"deposit_held":            "Đã đặt cọc, tiền giữ tại Kho bạc",
	"contract_signing":        "Đang công chứng hợp đồng",
	"registering":             "Đang đăng bộ, sang tên",
	"completed":               "Hoàn tất",
	"suspended":               "Tạm dừng do tranh chấp hoặc ngăn chặn",
	"returned":                "Bị trả lại",
	"cancelled":               "Công dân thu hồi",
}

// planned là một thông báo cần xếp cho mọi công dân của hồ sơ.
type planned struct {
	template string
	vars     func(caseCode string) map[string]string
}

// Handle là kafka.Handler.
func (h *Handler) Handle(ctx context.Context, env kafka.Envelope) error {
	var (
		p      *planned
		caseID string
		err    error
	)
	switch env.EventName {
	case "case.state_changed":
		p, caseID, err = stateChanged(env)
	case "case.supplement_requested":
		p, caseID, err = supplementRequested(env)
	case "case.rejected":
		p, caseID, err = rejected(env)
	default:
		return nil
	}
	if err != nil {
		return retry.Permanent(fmt.Errorf("%s: %w", env.EventName, err))
	}
	if p == nil {
		return nil
	}
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("%s phiên bản %d chưa hỗ trợ", env.EventName, env.EventVersion))
	}
	code, citizens, err := h.Cases.Resolve(ctx, caseID)
	if errors.Is(err, ErrCaseNotFound) {
		return retry.Permanent(err)
	}
	if err != nil {
		return err
	}
	link := "/ho-so/" + caseID // CẦN CHỐT: T2.4-DEEP-LINK — đường dẫn màn CitizenCaseDetail.
	for _, cid := range citizens {
		t := dispatch.Task{SchemaVersion: dispatch.TaskSchemaVersion, DedupKey: p.template + ":" + caseID + ":" + env.EventID,
			TemplateCode: p.template, Channel: "in_app", Recipient: dispatch.Recipient{Kind: "citizen", ID: cid},
			Variables: p.vars(code), CaseID: &caseID, DeepLink: &link}
		// message_id ổn định theo (sự kiện, người nhận, kênh): phát lại sự kiện không sinh tác vụ mới.
		mid := uuid.NewSHA1(uuid.NameSpaceOID, []byte(env.EventID+"|"+p.template+"|"+cid+"|in_app")).String()
		if err := dispatch.Enqueue(ctx, h.Publisher, mid, t); err != nil {
			if errors.Is(err, dispatch.ErrInvalidTask) {
				return retry.Permanent(err)
			}
			return fmt.Errorf("xếp tác vụ gửi thông báo: %w", err)
		}
	}
	h.Logger.InfoContext(ctx, "đã xếp thông báo từ sự kiện", slog.String("event_name", env.EventName),
		slog.String("event_id", env.EventID), slog.String("case_id", caseID), slog.Int("recipients", len(citizens)))
	return nil
}

func decode(env kafka.Envelope, v any) error {
	if err := json.Unmarshal(env.Payload, v); err != nil {
		return fmt.Errorf("đọc payload: %w", err)
	}
	return nil
}

func stateChanged(env kafka.Envelope) (*planned, string, error) {
	var pl struct {
		CaseID  string `json:"case_id"`
		ToState string `json:"to_state"`
	}
	if err := decode(env, &pl); err != nil {
		return nil, "", err
	}
	if uuid.Validate(pl.CaseID) != nil {
		return nil, "", errors.New("case_id không phải UUID")
	}
	// draft: công dân tự tạo; rejected, awaiting_supplement: có sự kiện riêng case.rejected,
	// case.supplement_requested mang hạn khiếu nại và hạn bổ sung (đề xuất, tránh báo hai lần).
	switch pl.ToState {
	case "draft", "rejected", "awaiting_supplement":
		return nil, pl.CaseID, nil
	}
	label, ok := stateLabels[pl.ToState]
	if !ok {
		return nil, "", fmt.Errorf("to_state không thuộc case_state: %q", pl.ToState)
	}
	return &planned{template: "case_state_changed", vars: func(code string) map[string]string {
		return map[string]string{"case_code": code, "state_label": label}
	}}, pl.CaseID, nil
}

func supplementRequested(env kafka.Envelope) (*planned, string, error) {
	var pl struct {
		CaseID string    `json:"case_id"`
		DueAt  time.Time `json:"due_at"`
	}
	if err := decode(env, &pl); err != nil {
		return nil, "", err
	}
	if uuid.Validate(pl.CaseID) != nil || pl.DueAt.IsZero() {
		return nil, "", errors.New("thiếu case_id hoặc due_at")
	}
	return &planned{template: "supplement_requested", vars: func(code string) map[string]string {
		return map[string]string{"case_code": code, "due_date": formatDate(pl.DueAt)}
	}}, pl.CaseID, nil
}

func rejected(env kafka.Envelope) (*planned, string, error) {
	var pl struct {
		CaseID           string    `json:"case_id"`
		LegalBasis       string    `json:"legal_basis"`
		AppealDeadlineAt time.Time `json:"appeal_deadline_at"`
	}
	if err := decode(env, &pl); err != nil {
		return nil, "", err
	}
	if uuid.Validate(pl.CaseID) != nil || pl.LegalBasis == "" || pl.AppealDeadlineAt.IsZero() {
		return nil, "", errors.New("thiếu case_id, legal_basis hoặc appeal_deadline_at")
	}
	return &planned{template: "case_rejected", vars: func(code string) map[string]string {
		return map[string]string{"case_code": code, "legal_basis": pl.LegalBasis, "appeal_deadline": formatDate(pl.AppealDeadlineAt)}
	}}, pl.CaseID, nil
}
