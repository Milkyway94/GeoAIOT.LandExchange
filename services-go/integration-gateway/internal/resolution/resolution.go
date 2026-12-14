// Package resolution chứa quy tắc quyết định xử lý một bản ghi hàng đợi lỗi đồng bộ
// (POST /admin/sync-errors/{id}/resolve; docs/04 mục 3.14 QT-I1..QT-I5; docs/05 mục 5.10, 5.11).
//
// Cán bộ chỉ ghi PHÁN QUYẾT về sự lệch, không sửa giá trị đã đồng bộ từ iLIS, và sàn không ghi
// về iLIS (CLAUDE.md ràng buộc 3; docs/05 mục 5.11 nguyên tắc 1). Gói này không có nhánh nào
// tự chọn bên đúng: mọi kết quả đến từ hành động cán bộ chọn.
package resolution

import (
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"slices"
	"strings"
	"time"
	"unicode/utf8"
)

// Hành động theo enum chk_seq_action (db/land_parcel V001) và OpenAPI.
const (
	ActionConfirmExternal = "confirm_external"
	ActionConfirmPlatform = "confirm_platform"
	ActionSelectAdminUnit = "select_admin_unit"
	ActionManualAssign    = "manual_assign"
	ActionNoAction        = "no_action"
)

// Mã lỗi (enum sync_error_code, db/common V001).
const (
	CodeMismatchOwner  = "e_mismatch_owner"
	CodeAreaDiff       = "e_area_diff"
	CodeAddrUnresolved = "e_addr_unresolved"
	CodeTreasuryRef    = "e_treasury_ref"
	CodeCertNotFound   = "e_cert_not_found"
	CodeOther          = "e_other"
)

// MinNoteRunes là độ dài tối thiểu của resolution_note (OpenAPI minLength: 10).
const MinNoteRunes = 10

// Request là thân yêu cầu resolve.
type Request struct {
	Action        string `json:"resolution_action"`
	AdminUnitCode string `json:"admin_unit_code"`
	Note          string `json:"resolution_note"`
	UnlockParcel  bool   `json:"unlock_parcel"`
}

// Current là trạng thái hiện hành của bản ghi lỗi cần để quyết định.
type Current struct {
	ID         string
	ErrorCode  string
	Status     string // enum sync_error_status
	ParcelID   string // rỗng khi thửa chưa có trên sàn
	Candidates []string
}

// Decision là kết quả đã kiểm.
type Decision struct {
	Action        string
	Status        string // enum sync_error_status sau quyết định
	Note          string
	AdminUnitCode string
	UnlockParcel  bool
}

// FieldError là lỗi một trường đầu vào.
type FieldError struct {
	Field string
	Issue string
}

func (e *FieldError) Error() string { return e.Field + ": " + e.Issue }

// ErrClosed báo bản ghi đã được xử lý (resolved, ignored); không mở lại, không ghi đè phán quyết.
var ErrClosed = fmt.Errorf("bản ghi lỗi đồng bộ đã được xử lý")

// allowedActions là hành động hợp lệ theo mã lỗi, đúng docs/04 QT-I7 (đề xuất của tài liệu, task
// T2.C3):
//   - e_mismatch_owner, e_area_diff: confirm_external, confirm_platform;
//   - e_addr_unresolved: chỉ select_admin_unit (QT-I3); không có no_action (QT-I8);
//   - e_treasury_ref: không hành động nào ở đường dẫn này. CẦN CHỐT: CC-175 — gán thủ công dòng sao
//     kê đi qua POST /admin/reconciliations/{id}/resolve của transaction-service;
//   - e_cert_not_found, e_other: confirm_external, confirm_platform, no_action (tạm, CC-175).
//
// manual_assign không hợp lệ với mã nào: chuyển cán bộ khác và yêu cầu công dân bổ sung không phải
// resolution_action, bản ghi giữ open hoặc investigating (QT-I7).
var allowedActions = map[string][]string{
	CodeMismatchOwner:  {ActionConfirmExternal, ActionConfirmPlatform},
	CodeAreaDiff:       {ActionConfirmExternal, ActionConfirmPlatform},
	CodeAddrUnresolved: {ActionSelectAdminUnit},
	CodeTreasuryRef:    {},
	CodeCertNotFound:   {ActionConfirmExternal, ActionConfirmPlatform, ActionNoAction},
	CodeOther:          {ActionConfirmExternal, ActionConfirmPlatform, ActionNoAction},
}

// Allowed trả bản sao danh sách hành động hợp lệ với mã lỗi; mã lạ trả rỗng.
func Allowed(code string) []string { return slices.Clone(allowedActions[code]) }

// actionIssue là thông điệp lỗi trường resolution_action không hợp lệ với mã lỗi.
func actionIssue(code string) string {
	if code == CodeTreasuryRef {
		return "e_treasury_ref chưa nhận hành động nào ở đường dẫn này; gán thủ công dòng sao kê qua " +
			"POST /admin/reconciliations/{id}/resolve (QT-I7, CC-175)"
	}
	acts := allowedActions[code]
	if len(acts) == 0 {
		return "mã lỗi " + code + " không có hành động hợp lệ"
	}
	return "không hợp lệ với mã lỗi " + code + "; chỉ nhận " + strings.Join(acts, ", ") + " (QT-I7)"
}

// Decide kiểm yêu cầu với bản ghi hiện hành và trả quyết định. Hành động sai tổ hợp với mã lỗi là
// lỗi trường (400 VALIDATION_FAILED, QT-I7). no_action chuyển ignored, mọi hành động khác chuyển
// resolved (QT-I8); cả hai bắt buộc resolution_note và đều ghi nhật ký kèm ghi mốc (QT-I5).
func Decide(cur Current, req Request) (Decision, error) {
	if cur.Status == "resolved" || cur.Status == "ignored" {
		return Decision{}, ErrClosed
	}
	note := strings.TrimSpace(req.Note)
	if utf8.RuneCountInString(note) < MinNoteRunes {
		return Decision{}, &FieldError{"resolution_note", fmt.Sprintf("bắt buộc, tối thiểu %d ký tự", MinNoteRunes)}
	}
	if !slices.Contains(allowedActions[cur.ErrorCode], req.Action) {
		return Decision{}, &FieldError{"resolution_action", actionIssue(cur.ErrorCode)}
	}
	code := strings.TrimSpace(req.AdminUnitCode)
	switch {
	case req.Action == ActionSelectAdminUnit && code == "":
		return Decision{}, &FieldError{"admin_unit_code", "bắt buộc khi resolution_action là select_admin_unit"}
	case req.Action == ActionSelectAdminUnit && !slices.Contains(cur.Candidates, code):
		return Decision{}, &FieldError{"admin_unit_code", "phải thuộc danh sách đơn vị ứng viên (QT-I3)"}
	case req.Action != ActionSelectAdminUnit && code != "":
		return Decision{}, &FieldError{"admin_unit_code", "chỉ dùng với select_admin_unit"}
	}
	if req.UnlockParcel {
		// Mở khoá chỉ khi phán quyết kết thúc lệch và có thửa trên sàn; "không xử lý" giữ khoá
		// (docs/05 mục 5.11 nguyên tắc 2).
		if cur.ParcelID == "" {
			return Decision{}, &FieldError{"unlock_parcel", "bản ghi lỗi không gắn thửa đất trên sàn"}
		}
		if req.Action == ActionNoAction {
			return Decision{}, &FieldError{"unlock_parcel", "không mở khoá khi không xử lý"}
		}
	}
	status := "resolved"
	if req.Action == ActionNoAction {
		status = "ignored"
	}
	return Decision{Action: req.Action, Note: note, AdminUnitCode: code, UnlockParcel: req.UnlockParcel,
		Status: status}, nil
}

// Record là bản ghi quyết định được ghi mốc (ledger_record_type sync_error_resolution).
type Record struct {
	SyncErrorID   string
	EndpointCode  string
	ErrorCode     string
	ParcelID      string
	Action        string
	Status        string
	Note          string
	AdminUnitCode string
	UnlockParcel  bool
	DecidedBy     string
	DecidedAt     time.Time
	Version       int
}

// CanonicalVersion là phiên bản cách tuần tự hoá Record. Không đổi cách tuần tự hoá của một phiên
// bản đã dùng (docs/09 mục 9.6).
const CanonicalVersion = 1

// Canonical tuần tự hoá chuẩn Record, phiên bản 1 (đề xuất của task T2.10; cùng quy tắc
// land-parcel-service RecordHash và blockchain-service canon): đối tượng JSON, khoá sắp theo thứ tự
// byte, không khoảng trắng, không thoát HTML, chuỗi rỗng là null, thời điểm RFC 3339 giờ UTC đến
// nano giây.
func Canonical(r Record) ([]byte, error) {
	opt := func(s string) any {
		if s == "" {
			return nil
		}
		return s
	}
	m := map[string]any{
		"canonicalization_version": CanonicalVersion,
		"sync_error_id":            r.SyncErrorID,
		"endpoint_code":            r.EndpointCode,
		"error_code":               r.ErrorCode,
		"parcel_id":                opt(r.ParcelID),
		"resolution_action":        r.Action,
		"status":                   r.Status,
		"resolution_note":          r.Note,
		"admin_unit_code":          opt(r.AdminUnitCode),
		"unlock_parcel":            r.UnlockParcel,
		"resolved_by":              r.DecidedBy,
		"resolved_at":              r.DecidedAt.UTC().Format(time.RFC3339Nano),
		"version":                  r.Version,
	}
	var buf bytes.Buffer
	enc := json.NewEncoder(&buf)
	enc.SetEscapeHTML(false)
	if err := enc.Encode(m); err != nil { // map: khoá đã sắp theo thứ tự byte
		return nil, fmt.Errorf("tuần tự hoá bản ghi quyết định: %w", err)
	}
	return bytes.TrimRight(buf.Bytes(), "\n"), nil
}

// Hash trả sha256 hex chữ thường của Canonical(r).
func Hash(r Record) (string, error) {
	b, err := Canonical(r)
	if err != nil {
		return "", err
	}
	sum := sha256.Sum256(b)
	return hex.EncodeToString(sum[:]), nil
}
