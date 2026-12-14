package adminapi

import (
	"encoding/json"
	"log/slog"
	"net/http"
	"sort"
	"strings"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

// Mã thao tác của các lần đọc nhật ký (docs/09 mục 9.5: "Việc xem nhật ký là hành vi được ghi nhật ký";
// task T2.C3 nêu ba đường dẫn audit-logs, security-alerts, proof). Dòng ghi thẳng vào audit_log của chính
// service (db/blockchain V001: bản ghi kiểm toán của blockchain-service không qua outbox), category
// data_access, target_type audit_log, không mang bản ghi ghi mốc. Năm mã theo danh mục mã thao tác của
// docs/09 mục 9.5 (nhóm "Đọc nhật ký", thêm ở T2.C5); ba mã cuối không dùng tiền tố security.alert. để
// không lẫn với dòng cảnh báo security.alert.<alert_code>.
const (
	actionAuditRead        = "audit.read"
	actionAuditReadOwn     = "audit.read_own"
	actionProofRead        = "audit.proof.read"
	actionAlertsRead       = "audit.security_alert.read"
	actionAlertAcknowledge = "audit.security_alert.acknowledge"

	readCategory      = "data_access"
	readSourceService = "blockchain-service"
	readTargetType    = "audit_log"
	// fallbackActorLabel khi không có cả họ tên lẫn vai trò thẩm quyền (OfficerRef: client hiển thị "cán bộ").
	fallbackActorLabel = "Cán bộ"
)

// readPermissions là mã quyền thẩm quyền của từng thao tác đọc (để chọn vai trò theo docs/06 AC-060). audit.read và
// proof dùng audit.read nếu cán bộ có, ngoài ra audit.read_own (xem actionFor).
var readPermissions = map[string]string{
	actionAuditRead:        access.PermAuditRead,
	actionAuditReadOwn:     access.PermAuditReadOwn,
	actionAlertsRead:       access.PermSecurityAlertRead,
	actionAlertAcknowledge: access.PermSecurityAlertRead,
}

// roleNames là identity.role.name (db/identity V001, mục 12.3). CẦN CHỐT: T3.1b-ROLE-NAME — OfficerRole
// (access_service.proto) chưa có tên hiển thị vai trò nên tạm chép từ dữ liệu khởi tạo; statistics_officer chưa chốt
// (V001 ghi chú) nên không có tên, khi đó nhãn chỉ còn họ tên.
var roleNames = map[string]string{
	"receiving_officer":    "Cán bộ tiếp nhận",
	"verification_officer": "Cán bộ xác thực",
	"unit_leader":          "Lãnh đạo đơn vị",
	"system_admin":         "Quản trị hệ thống",
}

// permissionFor trả mã quyền thẩm quyền của thao tác.
func permissionFor(a access.Context, action string) string {
	if p, ok := readPermissions[action]; ok {
		return p
	}
	if a.Has(access.PermAuditRead) {
		return access.PermAuditRead
	}
	return access.PermAuditReadOwn
}

// ActorLabel dựng actor_label theo docs/04 QT-AA1: "<họ tên> (<tên vai trò thẩm quyền>)"; thiếu họ tên thì chỉ tên vai
// trò; thiếu tên vai trò thì chỉ họ tên; thiếu cả hai thì "Cán bộ". Không bao giờ dạng officer:<uuid>.
func ActorLabel(fullName, roleCode string) string {
	name, role := strings.TrimSpace(fullName), roleNames[roleCode]
	switch {
	case name != "" && role != "":
		return name + " (" + role + ")"
	case name != "":
		return name
	case role != "":
		return role
	}
	return fallbackActorLabel
}

var readLabels = map[string]string{
	actionAuditRead:        "Xem nhật ký kiểm toán",
	actionAuditReadOwn:     "Xem nhật ký kiểm toán của mình",
	actionProofRead:        "Xem bằng chứng ghi mốc",
	actionAlertsRead:       "Xem cảnh báo bảo mật",
	actionAlertAcknowledge: "Ghi nhận đã xem cảnh báo bảo mật",
}

// queryDetails trả tham số truy vấn (đã qua kiểm) để ghi vào details của dòng ghi lần đọc. Bỏ cursor
// (giá trị mờ, không mang thông tin lọc).
func queryDetails(r *http.Request) map[string]string {
	out := map[string]string{}
	keys := make([]string, 0, len(r.URL.Query()))
	for k := range r.URL.Query() {
		keys = append(keys, k)
	}
	sort.Strings(keys)
	for _, k := range keys {
		if k != "cursor" {
			out[k] = r.URL.Query().Get(k)
		}
	}
	return out
}

// readRow dựng dòng audit_log ghi một lần đọc hoặc thao tác của cán bộ trên nhật ký.
func (h *Handler) readRow(r *http.Request, c caller, action string, targetID *string, details map[string]any) (canon.AuditRow, error) {
	ctx := r.Context()
	var fullName string
	if names, err := h.Access.OfficerNames(ctx, []string{c.access.OfficerID}); err != nil {
		h.Logger.WarnContext(ctx, "không lấy được họ tên cán bộ cho nhật ký lần đọc", slog.Any("err", err))
	} else if n, ok := names[c.access.OfficerID]; ok {
		fullName = n.FullName
	}
	roleCode := c.access.AuthorityRole(permissionFor(c.access, action))
	label := ActorLabel(fullName, roleCode)
	if details == nil {
		details = map[string]any{}
	}
	raw, err := json.Marshal(details)
	if err != nil {
		return canon.AuditRow{}, err
	}
	if raw, err = canon.Normalize(raw); err != nil {
		return canon.AuditRow{}, err
	}
	officer := c.access.OfficerID
	reqID := c.requestID
	row := canon.AuditRow{ID: kafka.NewEventID(), OccurredAt: h.now(), Category: readCategory, ActionCode: action,
		ActionLabel: readLabels[action], ActorKind: string(kafka.ActorOfficer), ActorOfficerID: &officer, ActorLabel: label,
		Result: "success", RequestID: &reqID, SourceService: readSourceService, Details: raw,
		AnchorMode: string(ledger.ModeBatch)}
	if roleCode != "" {
		row.ActorRoleCode = &roleCode
	}
	tt := readTargetType
	row.TargetType, row.TargetID = &tt, targetID
	if ip := verify.ClientIP(r, h.TrustedProxies); ip != nil {
		s := ip.String()
		row.ClientIP = &s
	}
	if ua := r.UserAgent(); ua != "" {
		row.UserAgent = &ua
	}
	if sid := c.principal.SessionID; sid != "" {
		row.SessionID = &sid
	}
	return row, nil
}

// logRead ghi dòng audit_log của một lần đọc nhật ký. Ghi không được thì yêu cầu thất bại (không trả dữ
// liệu nhật ký mà không ghi lần đọc). Dòng này không tự sinh dòng ghi lần đọc khác.
func (h *Handler) logRead(r *http.Request, c caller, action string, targetID *string, details map[string]any) error {
	row, err := h.readRow(r, c, action, targetID, details)
	if err != nil {
		return err
	}
	_, err = h.Store.RecordAudit(r.Context(), row, nil, nil)
	return err
}
