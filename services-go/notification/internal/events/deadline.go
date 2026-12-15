package events

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"slices"
	"strings"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/template"
)

// Mẫu thông báo nhắc hạn gửi cán bộ (dữ liệu khởi tạo seed/*.json). Chủ đề privacy_request, periodic_report
// (db/notification V005): nghĩa vụ thời hạn của cán bộ, không tắt được.
const (
	PrivacyDueSoonTemplate        = "privacy_request_due_soon"
	PrivacyOverdueTemplate        = "privacy_request_overdue"
	PeriodicReportOverdueTemplate = "periodic_report_overdue"
)

// unitLeaderRole là role.code của lãnh đạo đơn vị (db/identity V001).
const unitLeaderRole = "unit_leader"

// Đường dẫn màn quản trị (docs/07): A-17 "Yêu cầu của chủ thể dữ liệu", A-20 "Báo cáo định kỳ theo biểu mẫu".
const (
	privacyDeepLink        = "/admin/yeu-cau-du-lieu"
	periodicReportDeepLink = "/admin/bao-cao-dinh-ky"
)

// ErrNoRecipients: sự kiện nhắc hạn không có cán bộ nào nhận (không có cán bộ được giao, không có lãnh đạo đơn vị
// nào phủ phường, xã hay toàn thành phố). Không thử lại (dữ liệu không đổi giữa các lần), đưa vào dead letter để
// vận hành thấy và phát lại sau khi bổ sung phân công; không bỏ âm thầm vì thời hạn là luật định.
var ErrNoRecipients = errors.New("không xác định được cán bộ nhận thông báo thời hạn")

// UnitOfficers tra cán bộ nhận thông báo (identity.Client).
type UnitOfficers interface {
	// OfficersInUnit: cán bộ ACTIVE có vai trò roleCode và phạm vi phủ adminUnitCode, gồm cả người có phạm vi toàn
	// thành phố (AccessService.ListOfficersForAssignment).
	OfficersInUnit(ctx context.Context, roleCode, adminUnitCode string) ([]string, error)
	// CityWideOfficers: cán bộ ACTIVE có vai trò roleCode và phạm vi toàn thành phố
	// (AccessService.ListCityWideOfficersByRole, task T4.C2): người nhận của sự kiện không gắn phường, xã.
	CityWideOfficers(ctx context.Context, roleCode string) ([]string, error)
}

type privacyDeadlinePayload struct {
	RequestID         string    `json:"request_id"`
	RequestCode       string    `json:"request_code"`
	DueAt             time.Time `json:"due_at"`
	AdminUnitCode     *string   `json:"admin_unit_code"`
	AssignedOfficerID *string   `json:"assigned_officer_id"`
}

func (p privacyDeadlinePayload) validate() error {
	switch {
	case uuid.Validate(p.RequestID) != nil:
		return errors.New("request_id phải là UUID")
	case strings.TrimSpace(p.RequestCode) == "":
		return errors.New("thiếu request_code")
	case p.DueAt.IsZero():
		return errors.New("thiếu due_at")
	case p.AssignedOfficerID != nil && uuid.Validate(*p.AssignedOfficerID) != nil:
		return errors.New("assigned_officer_id phải là UUID")
	}
	return validUnit(p.AdminUnitCode)
}

type periodicOverduePayload struct {
	PeriodicReportID string    `json:"periodic_report_id"`
	ScheduleCode     string    `json:"schedule_code"`
	PeriodLabel      string    `json:"period_label"`
	DueAt            time.Time `json:"due_at"`
	AdminUnitCode    *string   `json:"admin_unit_code"`
}

func (p periodicOverduePayload) validate() error {
	switch {
	case uuid.Validate(p.PeriodicReportID) != nil:
		return errors.New("periodic_report_id phải là UUID")
	case strings.TrimSpace(p.ScheduleCode) == "":
		return errors.New("thiếu schedule_code")
	case strings.TrimSpace(p.PeriodLabel) == "":
		return errors.New("thiếu period_label")
	case p.DueAt.IsZero():
		return errors.New("thiếu due_at")
	}
	return validUnit(p.AdminUnitCode)
}

func validUnit(code *string) error {
	if code != nil && strings.TrimSpace(*code) == "" {
		return errors.New("admin_unit_code rỗng (types.v1 admin_unit_code: minLength 1)")
	}
	return nil
}

// deadlineNotice là một thông báo nhắc hạn cần xếp cho các cán bộ nhận.
type deadlineNotice struct {
	template, subjectID, deepLink string
	vars                          map[string]string
	adminUnitCode                 *string
	// assigned là cán bộ được giao xử lý (nhận cùng lãnh đạo); nil khi chưa giao hoặc sự kiện không có.
	assigned *string
}

// privacyDeadline xử lý privacy_request.due_soon v1 và privacy_request.overdue v1 (topic gddd.domain.privacy_request;
// docs/04 mục 4.2, QT-PR5, QT-PR6): thông báo TRONG ỨNG DỤNG cho cán bộ được giao (assigned_officer_id, task T4.C2)
// và lãnh đạo đơn vị theo admin_unit_code; vắng hoặc null thì lãnh đạo có phạm vi toàn thành phố. Biến mẫu chỉ có
// mã yêu cầu và hạn; sự kiện không mang dữ liệu cá nhân của chủ thể và handler không tra thêm.
func (h *Handler) privacyDeadline(ctx context.Context, env kafka.Envelope) error {
	tpl := PrivacyDueSoonTemplate
	if env.EventName == "privacy_request.overdue" {
		tpl = PrivacyOverdueTemplate
	}
	var pl privacyDeadlinePayload
	if err := decodeV1(env, &pl); err != nil {
		return err
	}
	if err := pl.validate(); err != nil {
		return retry.Permanent(fmt.Errorf("%s: %w", env.EventName, err))
	}
	return h.notifyDeadline(ctx, env, deadlineNotice{template: tpl, subjectID: strings.ToLower(pl.RequestID),
		deepLink: privacyDeepLink, adminUnitCode: pl.AdminUnitCode, assigned: pl.AssignedOfficerID,
		vars: map[string]string{"request_code": safeValue(pl.RequestCode, "Không xác định"), "due_at": formatDateTime(pl.DueAt)}})
}

// periodicReportOverdue xử lý periodic_report.overdue v1 (topic gddd.domain.periodic_report; docs/04 mục 4.2, QT-PP7;
// task T4.C2, đề xuất của tài liệu): thông báo trong ứng dụng cho lãnh đạo đơn vị theo admin_unit_code của kỳ; kỳ cấp
// thành phố (vắng hoặc null) thì lãnh đạo có phạm vi toàn thành phố. Sự kiện không chứa số liệu của kỳ.
func (h *Handler) periodicReportOverdue(ctx context.Context, env kafka.Envelope) error {
	var pl periodicOverduePayload
	if err := decodeV1(env, &pl); err != nil {
		return err
	}
	if err := pl.validate(); err != nil {
		return retry.Permanent(fmt.Errorf("%s: %w", env.EventName, err))
	}
	return h.notifyDeadline(ctx, env, deadlineNotice{template: PeriodicReportOverdueTemplate,
		subjectID: strings.ToLower(pl.PeriodicReportID), deepLink: periodicReportDeepLink, adminUnitCode: pl.AdminUnitCode,
		vars: map[string]string{"period_label": safeValue(pl.PeriodLabel, "Không xác định"),
			"schedule_code": safeValue(pl.ScheduleCode, "Không xác định"), "due_at": formatDateTime(pl.DueAt)}})
}

func decodeV1(env kafka.Envelope, v any) error {
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("%s phiên bản %d chưa hỗ trợ", env.EventName, env.EventVersion))
	}
	if err := decode(env, v); err != nil {
		return retry.Permanent(fmt.Errorf("%s: %w", env.EventName, err))
	}
	return nil
}

// formatDateTime hiển thị giờ, ngày theo Asia/Ho_Chi_Minh.
func formatDateTime(t time.Time) string { return t.In(displayZone).Format("15:04 02/01/2006") }

// notifyDeadline xếp một tác vụ in_app cho mỗi cán bộ nhận.
//
// Chống trùng: libs/go/kafka.Consumer khử trùng theo event_id; dedup_key theo (mẫu, đối tượng, cán bộ) nên một mốc
// nhắc chỉ sinh một thông báo cho mỗi người, kể cả khi bên phát phát lại với event_id mới.
func (h *Handler) notifyDeadline(ctx context.Context, env kafka.Envelope, n deadlineNotice) error {
	if _, _, err := h.Templates.TemplateTopic(ctx, n.template); err != nil {
		if template.IsDataError(err) {
			return retry.Permanent(err)
		}
		return err
	}
	recipients, err := h.deadlineRecipients(ctx, env.EventName, n)
	if err != nil {
		return err
	}
	link := n.deepLink
	for _, officerID := range recipients {
		t := dispatch.Task{SchemaVersion: dispatch.TaskSchemaVersion,
			DedupKey:     n.template + ":" + n.subjectID + ":" + officerID,
			TemplateCode: n.template, Channel: "in_app",
			Recipient: dispatch.Recipient{Kind: "officer", ID: officerID},
			Variables: n.vars, DeepLink: &link}
		if err := enqueue(ctx, h.Publisher, env.EventID, n.template, officerID, t); err != nil {
			return err
		}
	}
	h.Logger.InfoContext(ctx, "đã xếp thông báo thời hạn cho cán bộ", slog.String("event_name", env.EventName),
		slog.String("event_id", env.EventID), slog.String("subject_id", n.subjectID), slog.Int("recipients", len(recipients)))
	return nil
}

// deadlineRecipients trả cán bộ được giao (nếu có) cộng lãnh đạo đơn vị, mỗi người một lần. Lãnh đạo: theo phạm vi
// phủ admin_unit_code; vắng thì phạm vi toàn thành phố. Không có ai: ErrNoRecipients (lỗi vĩnh viễn, dead letter).
// Lỗi gọi identity-service: thử lại.
func (h *Handler) deadlineRecipients(ctx context.Context, eventName string, n deadlineNotice) ([]string, error) {
	if h.Officers == nil {
		return nil, errors.New("chưa cấu hình tra cán bộ nhận thông báo thời hạn")
	}
	var (
		leaders []string
		err     error
		scope   = "toàn thành phố"
	)
	if n.adminUnitCode == nil {
		leaders, err = h.Officers.CityWideOfficers(ctx, unitLeaderRole)
	} else {
		scope = *n.adminUnitCode
		leaders, err = h.Officers.OfficersInUnit(ctx, unitLeaderRole, *n.adminUnitCode)
	}
	if err != nil {
		return nil, err
	}
	var out []string
	add := func(id string) {
		id = strings.ToLower(id)
		if uuid.Validate(id) == nil && !slices.Contains(out, id) {
			out = append(out, id)
		}
	}
	if n.assigned != nil {
		add(*n.assigned)
	}
	for _, id := range leaders {
		add(id)
	}
	if len(leaders) == 0 {
		// Ghi nhật ký vận hành, không bỏ âm thầm (access_service.proto ListCityWideOfficersByRole).
		h.Logger.ErrorContext(ctx, "không có lãnh đạo đơn vị nào nhận thông báo thời hạn", slog.String("event_name", eventName),
			slog.String("subject_id", n.subjectID), slog.String("scope", scope), slog.Bool("has_assigned_officer", len(out) > 0))
	}
	if len(out) == 0 {
		return nil, retry.Permanent(fmt.Errorf("%w: %s, phạm vi %s", ErrNoRecipients, eventName, scope))
	}
	return out, nil
}
