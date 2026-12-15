package events

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"strings"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/template"
)

// Mẫu thông báo của hai sự kiện hạn yêu cầu chủ thể dữ liệu (dữ liệu khởi tạo seed/privacy_request_*.json).
const (
	PrivacyDueSoonTemplate = "privacy_request_due_soon"
	PrivacyOverdueTemplate = "privacy_request_overdue"
)

// unitLeaderRole là role.code của lãnh đạo đơn vị (db/identity V001).
const unitLeaderRole = "unit_leader"

// privacyDeepLink là đường dẫn màn A-17 "Yêu cầu của chủ thể dữ liệu" (docs/07 mục A-17).
const privacyDeepLink = "/admin/yeu-cau-du-lieu"

// ErrNoPrivacyRecipients: sự kiện hạn yêu cầu chủ thể dữ liệu không xác định được người nhận. Không thử lại
// (dữ liệu không đổi giữa các lần), đưa vào dead letter để vận hành thấy và phát lại sau khi sửa.
var ErrNoPrivacyRecipients = errors.New("không xác định được người nhận thông báo hạn yêu cầu của chủ thể dữ liệu")

// UnitOfficers trả cán bộ ACTIVE có vai trò roleCode và phạm vi phủ adminUnitCode (identity.Client.OfficersInUnit).
type UnitOfficers interface {
	OfficersInUnit(ctx context.Context, roleCode, adminUnitCode string) ([]string, error)
}

type privacyDeadlinePayload struct {
	RequestID     string    `json:"request_id"`
	RequestCode   string    `json:"request_code"`
	DueAt         time.Time `json:"due_at"`
	AdminUnitCode *string   `json:"admin_unit_code"`
}

func (p privacyDeadlinePayload) validate() error {
	switch {
	case uuid.Validate(p.RequestID) != nil:
		return errors.New("request_id phải là UUID")
	case strings.TrimSpace(p.RequestCode) == "":
		return errors.New("thiếu request_code")
	case p.DueAt.IsZero():
		return errors.New("thiếu due_at")
	case p.AdminUnitCode != nil && strings.TrimSpace(*p.AdminUnitCode) == "":
		return errors.New("admin_unit_code rỗng (types.v1 admin_unit_code: minLength 1)")
	}
	return nil
}

// privacyDeadline xử lý privacy_request.due_soon v1 và privacy_request.overdue v1 (topic gddd.domain.privacy_request;
// docs/04 mục 4.2, QT-PR5, QT-PR6; task T4.C0, đề xuất của tài liệu): tạo thông báo TRONG ỨNG DỤNG cho lãnh đạo đơn vị
// có phạm vi phủ admin_unit_code của yêu cầu. Biến mẫu chỉ có mã yêu cầu và hạn; sự kiện không mang dữ liệu cá nhân
// của chủ thể và handler không tra thêm.
//
// Người nhận (đề xuất của task T4.11):
//   - lãnh đạo đơn vị: AccessService.ListOfficersForAssignment(role_code = unit_leader, admin_unit_code), gồm cả lãnh
//     đạo có phạm vi toàn thành phố (phạm vi của họ phủ mọi phường, xã);
//   - cán bộ được giao (docs/04 mục 4.2 ghi cho due_soon): payload không có assigned_officer_id và không có RPC tra
//     yêu cầu, nên CHƯA báo được (ghi "Cần sửa hợp đồng" ở báo cáo T4.11).
//
// CẦN CHỐT: T4.11-PRIVACY-CITYWIDE — admin_unit_code vắng hoặc null thì hợp đồng nói "chỉ người nhận toàn thành phố",
// nhưng AccessService chưa có RPC liệt kê cán bộ theo phạm vi toàn thành phố. Tới khi có, sự kiện đó và sự kiện không
// có lãnh đạo nào nhận vào dead letter (không bỏ âm thầm, vì thời hạn 72 giờ là luật định).
//
// Chống trùng: libs/go/kafka.Consumer khử trùng theo event_id; dedup_key theo (mẫu, request_id, cán bộ) nên một mốc
// nhắc của một yêu cầu chỉ sinh một thông báo cho mỗi người, kể cả khi bên phát phát lại với event_id mới.
func (h *Handler) privacyDeadline(ctx context.Context, env kafka.Envelope) error {
	tpl := PrivacyDueSoonTemplate
	if env.EventName == "privacy_request.overdue" {
		tpl = PrivacyOverdueTemplate
	}
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("%s phiên bản %d chưa hỗ trợ", env.EventName, env.EventVersion))
	}
	var pl privacyDeadlinePayload
	if err := decode(env, &pl); err != nil {
		return retry.Permanent(fmt.Errorf("%s: %w", env.EventName, err))
	}
	if err := pl.validate(); err != nil {
		return retry.Permanent(fmt.Errorf("%s: %w", env.EventName, err))
	}
	if _, _, err := h.Templates.TemplateTopic(ctx, tpl); err != nil {
		if template.IsDataError(err) {
			return retry.Permanent(err)
		}
		return err
	}
	leaders, err := h.privacyRecipients(ctx, pl.AdminUnitCode)
	if err != nil {
		return err
	}
	requestID, link := strings.ToLower(pl.RequestID), privacyDeepLink
	vars := map[string]string{"request_code": safeValue(pl.RequestCode, "Không xác định"),
		"due_at": pl.DueAt.In(displayZone).Format("15:04 02/01/2006")}
	for _, officerID := range leaders {
		t := dispatch.Task{SchemaVersion: dispatch.TaskSchemaVersion,
			DedupKey:     tpl + ":" + requestID + ":" + officerID,
			TemplateCode: tpl, Channel: "in_app",
			Recipient: dispatch.Recipient{Kind: "officer", ID: officerID},
			Variables: vars, DeepLink: &link}
		if err := enqueue(ctx, h.Publisher, env.EventID, tpl, officerID, t); err != nil {
			return err
		}
	}
	h.Logger.InfoContext(ctx, "đã xếp thông báo hạn yêu cầu của chủ thể dữ liệu", slog.String("event_name", env.EventName),
		slog.String("event_id", env.EventID), slog.String("request_id", requestID), slog.Int("recipients", len(leaders)))
	return nil
}

// privacyRecipients trả lãnh đạo đơn vị có phạm vi phủ adminUnitCode. Không có mã đơn vị hay không có ai:
// ErrNoPrivacyRecipients (lỗi vĩnh viễn). Lỗi gọi identity-service: thử lại.
func (h *Handler) privacyRecipients(ctx context.Context, adminUnitCode *string) ([]string, error) {
	if adminUnitCode == nil || h.Officers == nil {
		h.Logger.ErrorContext(ctx, "sự kiện hạn yêu cầu không có admin_unit_code hoặc chưa cấu hình tra cán bộ; đưa vào dead letter")
		return nil, retry.Permanent(fmt.Errorf("%w: thiếu admin_unit_code (CẦN CHỐT T4.11-PRIVACY-CITYWIDE)", ErrNoPrivacyRecipients))
	}
	ids, err := h.Officers.OfficersInUnit(ctx, unitLeaderRole, *adminUnitCode)
	if err != nil {
		return nil, err
	}
	if len(ids) == 0 {
		h.Logger.ErrorContext(ctx, "không có lãnh đạo đơn vị nào có phạm vi phủ phường, xã của yêu cầu; đưa vào dead letter",
			slog.String("admin_unit_code", *adminUnitCode))
		return nil, retry.Permanent(fmt.Errorf("%w: phường, xã %s không có lãnh đạo đơn vị", ErrNoPrivacyRecipients, *adminUnitCode))
	}
	return ids, nil
}
