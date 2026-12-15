// Package events tiêu thụ sự kiện nghiệp vụ trên Kafka mà catalog.yaml ghi notification-service
// là bên tiêu thụ, và đổi thành tác vụ gửi thông báo trên RabbitMQ (gddd.tasks).
//
// Phạm vi (task T2.4, T2.4b; đề xuất của tài liệu):
//   - Ba sự kiện hồ sơ trên gddd.domain.case — case.state_changed, case.supplement_requested,
//     case.rejected — báo cho mọi công dân là bên của hồ sơ (CaseAccessService của
//     transaction-service, chỉ khoá định danh). Kênh trong ứng dụng luôn gửi (cả khi công dân rút
//     đồng ý, docs/09 mục căn cứ xử lý). Kênh ngoài (zalo, sms, email) gửi theo lựa chọn của công
//     dân lấy qua AccessService.GetCitizenContactPreferences (CC-154): kênh thuộc
//     notification_channels của công dân và channels của mẫu, chủ đề của mẫu thuộc
//     notification_topics, tài khoản ACTIVE, có địa chỉ hợp lệ.
//   - case.party_linked trên gddd.domain.case (task T3.8, QT-C19): báo trong ứng dụng cho công dân vừa được
//     gắn với một bên giao dịch (partylinked.go).
//   - security.session_revoked trên gddd.domain.security: báo chủ tài khoản trong ứng dụng khi
//     phiên bị người khác thu hồi (revoked_by_self = false), kèm lý do và người thực hiện (QT-SS8).
//   - privacy_request.due_soon, privacy_request.overdue trên gddd.domain.privacy_request (task T4.11,
//     QT-PR5, QT-PR6; T4.17): báo cán bộ được giao và lãnh đạo đơn vị trong ứng dụng (deadline.go).
//   - periodic_report.overdue trên gddd.domain.periodic_report (task T4.17, QT-PP7): báo lãnh đạo đơn vị
//     trong ứng dụng (deadline.go).
//
// Các sự kiện khác trên các topic này bị bỏ qua. Khử trùng theo event_id, thử lại, dead letter
// gddd.domain.dlt.notification-service do libs/go/kafka.Consumer đảm nhận.
package events

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"slices"
	"time"
	_ "time/tzdata" // image distroless không có dữ liệu múi giờ

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/channel"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/template"
)

// Topics là các topic Kafka service tiêu thụ (catalog.yaml kafka_topic).
var Topics = []string{kafka.TopicForEvent("case.state_changed"), kafka.TopicForEvent("security.session_revoked"),
	kafka.TopicForEvent("privacy_request.due_soon"), kafka.TopicForEvent("periodic_report.overdue")}

// ErrCaseNotFound là hồ sơ không có: không thử lại.
var ErrCaseNotFound = errors.New("không có hồ sơ")

// CaseRecipients trả mã hồ sơ và mã công dân của các bên (kể cả người tạo hồ sơ).
type CaseRecipients interface {
	Resolve(ctx context.Context, caseID string) (caseCode string, citizenIDs []string, err error)
}

// Contacts trả lựa chọn kênh và địa chỉ nhận của công dân (identity.Client).
type Contacts interface {
	ContactOf(ctx context.Context, citizenID string) (identity.Contact, error)
}

// OfficerNames tra họ tên, đơn vị cán bộ (identity.Client.OfficerNames) cho nhãn người thu hồi phiên.
type OfficerNames interface {
	OfficerNames(ctx context.Context, ids []string) (map[string]identity.OfficerName, error)
}

// TemplateInfo trả topic và kênh của mẫu (store.TemplateTopic).
type TemplateInfo interface {
	TemplateTopic(ctx context.Context, code string) (topic string, channels []string, err error)
}

// Handler đổi sự kiện thành tác vụ.
type Handler struct {
	Cases    CaseRecipients
	Contacts Contacts
	// Names: nil thì nhãn người thu hồi lấy từ envelope.actor.label.
	Names OfficerNames
	// Officers: tra lãnh đạo đơn vị cho thông báo thời hạn gửi cán bộ (deadline.go).
	Officers  UnitOfficers
	Templates TemplateInfo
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
	if env.EventName == "security.session_revoked" {
		return h.sessionRevoked(ctx, env)
	}
	if env.EventName == "case.party_linked" {
		return h.partyLinked(ctx, env)
	}
	if env.EventName == "privacy_request.due_soon" || env.EventName == "privacy_request.overdue" {
		return h.privacyDeadline(ctx, env)
	}
	if env.EventName == "periodic_report.overdue" {
		return h.periodicReportOverdue(ctx, env)
	}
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
	topic, tplChannels, err := h.Templates.TemplateTopic(ctx, p.template)
	if err != nil {
		if template.IsDataError(err) {
			return retry.Permanent(err)
		}
		return err
	}
	code, citizens, err := h.Cases.Resolve(ctx, caseID)
	if errors.Is(err, ErrCaseNotFound) {
		return retry.Permanent(err)
	}
	if err != nil {
		return err
	}
	link := "/ho-so/" + caseID // CẦN CHỐT: T2.4-DEEP-LINK — đường dẫn màn CitizenCaseDetail.
	external := 0
	for _, cid := range citizens {
		base := dispatch.Task{SchemaVersion: dispatch.TaskSchemaVersion, DedupKey: p.template + ":" + caseID + ":" + env.EventID,
			TemplateCode: p.template, Recipient: dispatch.Recipient{Kind: "citizen", ID: cid},
			Variables: p.vars(code), CaseID: &caseID, DeepLink: &link}
		addrs, err := h.externalAddresses(ctx, cid, topic, tplChannels)
		if err != nil {
			return err
		}
		addrs["in_app"] = ""
		for _, ch := range template.Channels {
			addr, ok := addrs[ch]
			if !ok {
				continue
			}
			t := base
			t.Channel, t.Address = ch, addr
			if err := enqueue(ctx, h.Publisher, env.EventID, p.template, cid, t); err != nil {
				return err
			}
			if ch != "in_app" {
				external++
			}
		}
	}
	h.Logger.InfoContext(ctx, "đã xếp thông báo từ sự kiện", slog.String("event_name", env.EventName),
		slog.String("event_id", env.EventID), slog.String("case_id", caseID), slog.Int("recipients", len(citizens)),
		slog.Int("external_tasks", external))
	return nil
}

// externalAddresses trả địa chỉ theo kênh ngoài công dân đã chọn cho chủ đề của mẫu. Không có
// công dân ở identity-service: không gửi kênh ngoài (vẫn gửi trong ứng dụng). Địa chỉ là dữ liệu
// cá nhân: chỉ đi vào thông điệp tác vụ, không ghi nhật ký.
func (h *Handler) externalAddresses(ctx context.Context, citizenID, topic string, tplChannels []string) (map[string]string, error) {
	out := map[string]string{}
	if h.Contacts == nil {
		return out, nil
	}
	c, err := h.Contacts.ContactOf(ctx, citizenID)
	if errors.Is(err, identity.ErrNotFound) {
		return out, nil
	}
	if err != nil {
		return nil, err
	}
	// Chủ đề bắt buộc (account_security) không theo lựa chọn chủ đề của người nhận: không tắt được.
	if !c.Active || (!template.IsMandatoryTopic(topic) && !slices.Contains(c.Topics, topic)) {
		return out, nil
	}
	for _, ch := range []string{"zalo", "sms", "email"} {
		if !slices.Contains(c.Channels, ch) || !slices.Contains(tplChannels, ch) {
			continue
		}
		addr := c.Phone
		if ch == "email" {
			addr = c.Email
		}
		if !channel.ValidAddress(ch, addr) {
			h.Logger.WarnContext(ctx, "công dân chọn kênh nhưng chưa có địa chỉ hợp lệ, bỏ kênh",
				slog.String("citizen_id", citizenID), slog.String("channel", ch))
			continue
		}
		out[ch] = addr
	}
	return out, nil
}

// enqueue phát một tác vụ; message_id ổn định theo (sự kiện, mẫu, người nhận, kênh): phát lại sự
// kiện không sinh tác vụ mới.
func enqueue(ctx context.Context, pub dispatch.Publisher, eventID, tpl, recipient string, t dispatch.Task) error {
	mid := uuid.NewSHA1(uuid.NameSpaceOID, []byte(eventID+"|"+tpl+"|"+recipient+"|"+t.Channel)).String()
	if err := dispatch.Enqueue(ctx, pub, mid, t); err != nil {
		if errors.Is(err, dispatch.ErrInvalidTask) {
			return retry.Permanent(err)
		}
		return fmt.Errorf("xếp tác vụ gửi thông báo: %w", err)
	}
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
