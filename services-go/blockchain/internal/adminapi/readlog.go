package adminapi

import (
	"encoding/json"
	"log/slog"
	"net/http"
	"sort"
	"strings"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/services-go/blockchain/internal/canon"
	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/verify"
)

// Mã thao tác của các lần đọc nhật ký (docs/09 mục 9.5: "Việc xem nhật ký là hành vi được ghi nhật ký";
// task T2.C3 nêu ba đường dẫn audit-logs, security-alerts, proof). Dòng ghi thẳng vào audit_log của chính
// service (db/blockchain V001: bản ghi kiểm toán của blockchain-service không qua outbox), category
// data_access, không mang bản ghi ghi mốc.
//
// CẦN CHỐT: T2.3c-READ-ACTION-CODES — docs/09 mục 9.5 (danh mục mã thao tác) chưa có mã cho bốn thao
// tác dưới. Mã của danh sách nhật ký trùng mã quyền (quy ước của bảng đó); ba mã còn lại là đề xuất của
// task, KHÔNG dùng tiền tố security.alert. để không lẫn với dòng cảnh báo security.alert.<alert_code>.
const (
	actionAuditRead        = "audit.read"
	actionAuditReadOwn     = "audit.read_own"
	actionProofRead        = "audit.proof.read"
	actionAlertsRead       = "audit.security_alert.read"
	actionAlertAcknowledge = "audit.security_alert.acknowledge"

	readCategory      = "data_access"
	readSourceService = "blockchain-service"
	readTargetType    = "audit_log"
	// fallbackActorLabel khi identity-service không trả họ tên (OfficerRef: client hiển thị "cán bộ").
	fallbackActorLabel = "Cán bộ"
)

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
	label := fallbackActorLabel
	if names, err := h.Access.OfficerNames(ctx, []string{c.access.OfficerID}); err != nil {
		h.Logger.WarnContext(ctx, "không lấy được họ tên cán bộ cho nhật ký lần đọc", slog.Any("err", err))
	} else if n, ok := names[c.access.OfficerID]; ok && strings.TrimSpace(n.FullName) != "" {
		label = n.FullName
	}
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
	if len(c.access.RoleCodes) == 1 {
		role := c.access.RoleCodes[0]
		row.ActorRoleCode = &role
	}
	if targetID != nil {
		tt := readTargetType
		row.TargetType, row.TargetID = &tt, targetID
	}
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
