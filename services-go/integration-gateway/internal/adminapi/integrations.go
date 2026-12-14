package adminapi

// Tuyến /api/v1/admin/integrations* (contracts/openapi/integration-gateway.openapi.yaml, task T3.1):
//
//	GET    /api/v1/admin/integrations                        integration.read (identity V005, QT-IL8)
//	GET    /api/v1/admin/integrations/{code}                 integration.read
//	PATCH  /api/v1/admin/integrations/{code}                 config.integration, If-Match bắt buộc
//	GET    /api/v1/admin/integrations/api-calls              integration.log.read
//	GET    /api/v1/admin/integrations/api-calls/{id}         integration.log.read
//	POST   /api/v1/admin/integrations/api-calls/export       integration.log.export
//	POST   /api/v1/admin/integrations/{code}/verbose-logging integration.log.verbose_enable
//	DELETE /api/v1/admin/integrations/{code}/verbose-logging integration.log.verbose_enable
//
// Nhật ký gọi kết nối không có nội dung thông điệp (QT-IL1); kết xuất không bao giờ mang nội dung (QT-IL4).

import (
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"regexp"
	"strconv"
	"strings"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/access"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/resultcode"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// IntegrationStore là phần lưu trữ của tuyến /admin/integrations*.
type IntegrationStore interface {
	ListEndpoints(ctx context.Context, sc store.Scope, now time.Time) ([]store.Endpoint, store.EndpointMeta, error)
	GetEndpoint(ctx context.Context, sc store.Scope, code string) (store.Endpoint, error)
	PatchEndpoint(ctx context.Context, sc store.Scope, code string, version int, p store.EndpointPatch,
		audit func(before, after store.Endpoint) ([]events.Outbox, error)) (store.Endpoint, error)
	ListCalls(ctx context.Context, sc store.Scope, f store.CallFilter, after *store.CallCursor, limit int) ([]store.Call, bool, error)
	GetCall(ctx context.Context, sc store.Scope, id string) (store.Call, error)
	ExportCalls(ctx context.Context, sc store.Scope, f store.CallFilter, maxRecords int,
		audit func(count int) ([]events.Outbox, error)) ([]store.Call, int, error)
	OpenVerboseWindow(ctx context.Context, sc store.Scope, in store.VerboseWindow, now time.Time,
		audit func(store.VerboseWindow) ([]events.Outbox, error)) (store.VerboseWindow, error)
	CloseVerboseWindow(ctx context.Context, sc store.Scope, code, by string, now time.Time,
		audit func(store.VerboseWindow) ([]events.Outbox, error)) (store.VerboseWindow, error)
}

// Integrations phục vụ /admin/integrations*. Đặt riêng khỏi Handler để tuyến cũ không phụ thuộc.
type Integrations struct {
	*Handler
	Store IntegrationStore
	// Approvers đọc ngữ cảnh của người duyệt theo officer_id (QT-IL3).
	Approvers access.ByIDProvider
	// ExportMaxRecords là ngưỡng kết xuất không cần phê duyệt (QT-IL7, AC-032).
	// CẦN CHỐT: T3.1-EXPORT-THRESHOLD — đọc system_setting export_approval_records của reporting-service; tạm cấu hình.
	ExportMaxRecords int
	// OnLatencyWarning báo bộ giám sát ngưỡng mới sau PATCH; nil thì bỏ qua (áp từ lần khởi động sau).
	OnLatencyWarning func(code string, ms int)
}

// Register gắn tuyến. api-calls đăng ký trước {code} nhưng ServeMux chọn mẫu cụ thể hơn nên không lệ thuộc thứ tự.
func (h *Integrations) Register(mux *http.ServeMux) {
	mux.HandleFunc("GET /api/v1/admin/integrations", h.officer(access.PermIntegrationRead, h.list))
	mux.HandleFunc("GET /api/v1/admin/integrations/api-calls", h.officer(access.PermIntegrationLogRead, h.listCalls))
	mux.HandleFunc("GET /api/v1/admin/integrations/api-calls/{id}", h.officer(access.PermIntegrationLogRead, h.getCall))
	mux.HandleFunc("POST /api/v1/admin/integrations/api-calls/export", h.officer(access.PermIntegrationLogExport, h.export))
	mux.HandleFunc("GET /api/v1/admin/integrations/{code}", h.officer(access.PermIntegrationRead, h.get))
	mux.HandleFunc("PATCH /api/v1/admin/integrations/{code}", h.officer(access.PermConfigIntegration, h.patch))
	mux.HandleFunc("POST /api/v1/admin/integrations/{code}/verbose-logging", h.officer(access.PermIntegrationVerboseEnable, h.enableVerbose))
	mux.HandleFunc("DELETE /api/v1/admin/integrations/{code}/verbose-logging", h.officer(access.PermIntegrationVerboseEnable, h.disableVerbose))
}

func endpointView(e store.Endpoint) map[string]any {
	return map[string]any{"code": e.Code, "name": e.Name, "owner_agency": e.OwnerAgency, "purpose": e.Purpose,
		"status": e.Status, "sync_mode": e.SyncMode, "sync_schedule_cron": e.SyncScheduleCron, "avg_latency_ms": e.AvgLatencyMs,
		"latency_warning_ms": e.LatencyWarningMs, "last_sync_at": tsPtr(e.LastSyncAt), "pending_error_count": e.PendingErrorCount,
		"circuit_state": e.CircuitState, "risk_note": e.RiskNote, "is_active": e.IsActive, "version": e.Version,
		"calls_24h": e.Calls24h, "p95_latency_ms_24h": e.P95LatencyMs24h, "rejected_24h": e.Rejected24h,
		"success_rate_24h": e.SuccessRate24h}
}

func callView(c store.Call) map[string]any {
	return map[string]any{"id": c.ID, "endpoint_code": c.EndpointCode, "operation": c.Operation, "direction": c.Direction,
		"occurred_at": ts(c.OccurredAt), "http_status": c.HTTPStatus, "result_code": c.ResultCode, "latency_ms": c.LatencyMs,
		"retry_count": c.RetryCount, "trace_id": c.TraceID, "correlated_sync_job_id": c.CorrelatedSyncJobID,
		"message_body_recorded": c.MessageBodyRecorded, "case_code": c.CaseCode}
}

func (h *Integrations) list(w http.ResponseWriter, r *http.Request, c caller) {
	if len(r.URL.Query()) > 0 {
		for k := range r.URL.Query() {
			apperr.WriteHTTP(w, apperr.New(apperr.ValidationUnknownFilter,
				apperr.WithDetails(apperr.FieldDetail{Field: k, Issue: "tham số không được hỗ trợ"})), c.requestID)
			return
		}
	}
	items, m, err := h.Store.ListEndpoints(r.Context(), c.scope(), h.now())
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc danh sách đầu nối", err)
		return
	}
	data := make([]map[string]any, 0, len(items))
	for _, e := range items {
		data = append(data, endpointView(e))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": map[string]any{
		"active_connectors": m.ActiveConnectors, "total_connectors": m.TotalConnectors, "pending_errors": m.PendingErrors,
		"calls_24h": m.Calls24h, "success_rate_24h": m.SuccessRate24h, "avg_latency_ms": m.AvgLatencyMs}})
}

func (h *Integrations) get(w http.ResponseWriter, r *http.Request, c caller) {
	e, err := h.Store.GetEndpoint(r.Context(), c.scope(), r.PathValue("code"))
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc đầu nối", err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": endpointView(e)})
}

// parseIfMatch đọc version từ If-Match (bỏ W/ và nháy kép).
func parseIfMatch(r *http.Request) (int, error) {
	raw := strings.TrimSpace(r.Header.Get("If-Match"))
	if raw == "" {
		return 0, validation("If-Match", "bắt buộc, là version của bản ghi")
	}
	v, err := strconv.Atoi(strings.Trim(strings.TrimPrefix(raw, "W/"), `"`))
	if err != nil || v < 1 {
		return 0, validation("If-Match", "phải là số nguyên version")
	}
	return v, nil
}

// cronField: biểu thức cron năm trường (phút giờ ngày tháng thứ).
var cronField = regexp.MustCompile(`^(\*|[0-9]+(-[0-9]+)?)(/[0-9]+)?(,(\*|[0-9]+(-[0-9]+)?)(/[0-9]+)?)*$`)

func validCron(s string) bool {
	f := strings.Fields(s)
	if len(f) != 5 {
		return false
	}
	for _, x := range f {
		if !cronField.MatchString(x) {
			return false
		}
	}
	return true
}

// patchable là các trường PATCH nhận; trường khác của IntegrationEndpoint là chỉ đọc (do hệ thống duy trì hoặc dữ liệu
// khởi tạo) nên bị từ chối.
var patchable = map[string]bool{"sync_schedule_cron": true, "latency_warning_ms": true}

func decodePatch(raw []byte) (store.EndpointPatch, error) {
	var m map[string]json.RawMessage
	if err := json.Unmarshal(raw, &m); err != nil || m == nil {
		return store.EndpointPatch{}, validation("body", "phải là đối tượng JSON")
	}
	var p store.EndpointPatch
	for k, v := range m {
		if !patchable[k] {
			return p, validation(k, "trường chỉ đọc; PATCH chỉ sửa sync_schedule_cron và latency_warning_ms")
		}
		switch k {
		case "sync_schedule_cron":
			p.SetCron = true
			if string(v) == "null" {
				continue
			}
			var s string
			if json.Unmarshal(v, &s) != nil || !validCron(strings.TrimSpace(s)) {
				return p, validation(k, "biểu thức cron năm trường hoặc null")
			}
			s = strings.TrimSpace(s)
			p.SyncScheduleCron = &s
		case "latency_warning_ms":
			var n int
			if json.Unmarshal(v, &n) != nil || n < 1 || n > 600000 {
				return p, validation(k, "số nguyên mili giây từ 1 đến 600000")
			}
			p.LatencyWarningMs = &n
		}
	}
	if !p.SetCron && p.LatencyWarningMs == nil {
		return p, validation("body", "cần ít nhất một trường sửa")
	}
	return p, nil
}

func readBody(r *http.Request, limit int64) ([]byte, error) {
	b, err := io.ReadAll(io.LimitReader(r.Body, limit+1))
	if err != nil || int64(len(b)) > limit {
		return nil, validation("body", "đối tượng JSON, tối đa 4 KiB")
	}
	return b, nil
}

func (h *Integrations) patch(w http.ResponseWriter, r *http.Request, c caller) {
	ctx := r.Context()
	version, err := parseIfMatch(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	raw, err := readBody(r, maxTriggerBody)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	p, err := decodePatch(raw)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	code := r.PathValue("code")
	at := h.now()
	e, err := h.Store.PatchEndpoint(ctx, c.scope(), code, version, p, func(before, after store.Endpoint) ([]events.Outbox, error) {
		ev, err := events.NewOfficerAuditEntry(ctx, c.actor(), events.OfficerAudit{Category: "config_change", Audit: events.Audit{
			ActionCode: "integration.endpoint.update", ActionLabel: "Sửa cấu hình đầu nối " + after.Name,
			TargetType: "integration_endpoint", TargetLabel: after.Code, Result: "success",
			Details: map[string]any{"endpoint_code": after.Code,
				"before": map[string]any{"sync_schedule_cron": before.SyncScheduleCron, "latency_warning_ms": before.LatencyWarningMs},
				"after":  map[string]any{"sync_schedule_cron": after.SyncScheduleCron, "latency_warning_ms": after.LatencyWarningMs}},
		}}, at)
		return []events.Outbox{ev}, err
	})
	if err != nil {
		h.fail(ctx, w, c.requestID, "sửa đầu nối", err)
		return
	}
	if h.OnLatencyWarning != nil && p.LatencyWarningMs != nil {
		h.OnLatencyWarning(e.Code, e.LatencyWarningMs)
	}
	w.Header().Set("ETag", strconv.Itoa(e.Version))
	writeJSON(w, http.StatusOK, map[string]any{"data": endpointView(e)})
}

// ---- Nhật ký gọi kết nối ----

const defaultCallLimit = 50

// exportReportCode là report_code của luồng kết xuất có phê duyệt (reporting V004, docs/04 QT-IL7).
const exportReportCode = "integration_call_log"

var callFilterKeys = map[string]bool{"endpoint_code": true, "result_code": true, "occurred_from": true,
	"occurred_to": true, "min_latency_ms": true, "case_code": true}

type callFilterInput struct {
	EndpointCode string     `json:"endpoint_code"`
	ResultCode   string     `json:"result_code"`
	OccurredFrom *time.Time `json:"occurred_from"`
	OccurredTo   *time.Time `json:"occurred_to"`
	MinLatencyMs *int       `json:"min_latency_ms"`
	CaseCode     string     `json:"case_code,omitempty"`
}

func (in callFilterInput) filter() (store.CallFilter, error) {
	f := store.CallFilter{EndpointCode: strings.TrimSpace(in.EndpointCode), ResultCode: strings.TrimSpace(in.ResultCode),
		From: in.OccurredFrom, To: in.OccurredTo, MinLatencyMs: in.MinLatencyMs, CaseCode: strings.TrimSpace(in.CaseCode)}
	if f.ResultCode != "" && !resultcode.Valid(f.ResultCode) {
		return f, validation("result_code", "một mã của danh mục IntegrationResultCode (QT-IL10), ví dụ ok, http_503")
	}
	if f.CaseCode != "" && !store.ValidCaseCode(f.CaseCode) {
		return f, validation("case_code", "mã hồ sơ dạng XX-XX-000-0000")
	}
	if f.From != nil && f.To != nil && !f.From.Before(*f.To) {
		return f, validation("occurred_to", "phải sau occurred_from")
	}
	if f.MinLatencyMs != nil && *f.MinLatencyMs < 0 {
		return f, validation("min_latency_ms", "số nguyên không âm")
	}
	return f, nil
}

func parseCallQuery(r *http.Request) (store.CallFilter, *store.CallCursor, int, error) {
	q := r.URL.Query()
	var in callFilterInput
	limit := defaultCallLimit
	for k := range q {
		if k != "cursor" && k != "limit" && !callFilterKeys[k] {
			return store.CallFilter{}, nil, 0, apperr.New(apperr.ValidationUnknownFilter,
				apperr.WithDetails(apperr.FieldDetail{Field: k, Issue: "tham số không được hỗ trợ"}))
		}
	}
	if v := q.Get("limit"); v != "" {
		n, err := strconv.Atoi(v)
		if err != nil || n < 1 || n > maxPageSize {
			return store.CallFilter{}, nil, 0, validation("limit", "số nguyên từ 1 đến 100")
		}
		limit = n
	}
	in.EndpointCode, in.ResultCode, in.CaseCode = q.Get("endpoint_code"), q.Get("result_code"), q.Get("case_code")
	for _, k := range []string{"occurred_from", "occurred_to"} {
		if v := q.Get(k); v != "" {
			t, err := time.Parse(time.RFC3339, v)
			if err != nil {
				return store.CallFilter{}, nil, 0, validation(k, "mốc thời gian RFC 3339 có múi giờ")
			}
			if k == "occurred_from" {
				in.OccurredFrom = &t
			} else {
				in.OccurredTo = &t
			}
		}
	}
	if v := q.Get("min_latency_ms"); v != "" {
		n, err := strconv.Atoi(v)
		if err != nil {
			return store.CallFilter{}, nil, 0, validation("min_latency_ms", "số nguyên không âm")
		}
		in.MinLatencyMs = &n
	}
	f, err := in.filter()
	if err != nil {
		return f, nil, 0, err
	}
	var cur *store.CallCursor
	if v := q.Get("cursor"); v != "" {
		if cur, err = decodeCursor(v); err != nil {
			return f, nil, 0, err
		}
	}
	return f, cur, limit, nil
}

func encodeCursor(c store.Call) string {
	return base64.RawURLEncoding.EncodeToString([]byte(c.OccurredAt.UTC().Format(time.RFC3339Nano) + "|" + c.ID))
}

func decodeCursor(v string) (*store.CallCursor, error) {
	raw, err := base64.RawURLEncoding.DecodeString(v)
	bad := apperr.New(apperr.ValidationInvalidCursor)
	if err != nil {
		return nil, bad
	}
	at, id, ok := strings.Cut(string(raw), "|")
	if !ok || uuid.Validate(id) != nil {
		return nil, bad
	}
	t, err := time.Parse(time.RFC3339Nano, at)
	if err != nil {
		return nil, bad
	}
	return &store.CallCursor{OccurredAt: t, ID: id}, nil
}

func (h *Integrations) listCalls(w http.ResponseWriter, r *http.Request, c caller) {
	f, cur, limit, err := parseCallQuery(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	items, more, err := h.Store.ListCalls(r.Context(), c.scope(), f, cur, limit)
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc nhật ký gọi kết nối", err)
		return
	}
	data := make([]map[string]any, 0, len(items))
	for _, it := range items {
		data = append(data, callView(it))
	}
	var next any
	if more && len(items) > 0 {
		next = encodeCursor(items[len(items)-1])
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": map[string]any{"limit": limit, "next_cursor": next}})
}

func (h *Integrations) getCall(w http.ResponseWriter, r *http.Request, c caller) {
	id := r.PathValue("id")
	if uuid.Validate(id) != nil {
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), c.requestID)
		return
	}
	it, err := h.Store.GetCall(r.Context(), c.scope(), id)
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc một lần gọi", err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": callView(it)})
}

// export: thân là bộ lọc (callFilterInput, không trường lạ). Vượt ngưỡng thì 422 EXPORT_APPROVAL_REQUIRED, cán bộ đi
// luồng POST /api/v1/admin/exports có phê duyệt (QT-IL7). Kết xuất không mang nội dung thông điệp (QT-IL4).
func (h *Integrations) export(w http.ResponseWriter, r *http.Request, c caller) {
	ctx := r.Context()
	raw, err := readBody(r, maxTriggerBody)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	var in callFilterInput
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&in); err != nil {
		apperr.WriteHTTP(w, validation("body", "đối tượng JSON gồm endpoint_code, result_code, occurred_from, occurred_to, min_latency_ms, case_code"), c.requestID)
		return
	}
	f, err := in.filter()
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	at := h.now()
	items, total, err := h.Store.ExportCalls(ctx, c.scope(), f, h.ExportMaxRecords, func(n int) ([]events.Outbox, error) {
		ev, err := events.NewOfficerAuditEntry(ctx, c.actor(), events.OfficerAudit{Category: "export", Audit: events.Audit{
			ActionCode: "integration.api_calls.export", ActionLabel: "Kết xuất nhật ký gọi kết nối", TargetType: "integration_call_log",
			Result: "success", Details: map[string]any{"record_count": n, "filters": in, "message_body_included": false}}}, at)
		return []events.Outbox{ev}, err
	})
	if err != nil {
		var ae *apperr.Error
		if errors.As(err, &ae) && ae.Code == apperr.ExportApprovalRequired {
			// QT-IL7: giao diện tạo POST /api/v1/admin/exports với report_code integration_call_log, filters là thân này.
			apperr.WriteHTTP(w, apperr.New(apperr.ExportApprovalRequired, apperr.WithDetails(
				apperr.FieldDetail{Field: "record_count", Issue: strconv.Itoa(total) + " bản ghi, vượt " + strconv.Itoa(h.ExportMaxRecords)},
				apperr.FieldDetail{Field: "report_code", Issue: exportReportCode + ": tạo yêu cầu POST /api/v1/admin/exports, filters là thân yêu cầu này"})),
				c.requestID)
			return
		}
		h.fail(ctx, w, c.requestID, "kết xuất nhật ký gọi kết nối", err)
		return
	}
	data := make([]map[string]any, 0, len(items))
	for _, it := range items {
		data = append(data, callView(it))
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": map[string]any{"record_count": len(items), "generated_at": ts(at),
		"filters": in, "items": data}})
}

// ---- Ghi tạm nội dung thông điệp (QT-IL2, QT-IL3) ----

type verboseRequest struct {
	DurationMinutes     int    `json:"duration_minutes"`
	Reason              string `json:"reason"`
	ApprovedByOfficerID string `json:"approved_by_officer_id"`
}

func decodeVerbose(raw []byte) (verboseRequest, error) {
	var in verboseRequest
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&in); err != nil {
		return in, validation("body", "đối tượng JSON theo VerboseLoggingWindow")
	}
	in.Reason, in.ApprovedByOfficerID = strings.TrimSpace(in.Reason), strings.ToLower(strings.TrimSpace(in.ApprovedByOfficerID))
	switch {
	case in.DurationMinutes < 1 || in.DurationMinutes > 60:
		return in, validation("duration_minutes", "số nguyên từ 1 đến 60")
	case in.Reason == "" || len([]rune(in.Reason)) > 1000:
		return in, validation("reason", "bắt buộc, tối đa 1000 ký tự")
	case uuid.Validate(in.ApprovedByOfficerID) != nil:
		return in, validation("approved_by_officer_id", "mã cán bộ dạng UUID")
	}
	return in, nil
}

func windowView(v store.VerboseWindow) map[string]any {
	return map[string]any{"id": v.ID, "endpoint_code": v.EndpointCode, "enabled_by_officer_id": v.EnabledByOfficerID,
		"approved_by_officer_id": v.ApprovedByOfficerID, "reason": v.Reason, "duration_minutes": v.DurationMinutes,
		"started_at": ts(v.StartedAt), "expires_at": ts(v.ExpiresAt), "disabled_at": tsPtr(v.DisabledAt),
		"disabled_by_officer_id": v.DisabledByOfficerID, "payload_retention_days": v.PayloadRetentionDays}
}

// checkApprover: người duyệt khác người thực hiện, tài khoản đang hoạt động và có integration.log.verbose_enable.
// CẦN CHỐT: T3.1-VERBOSE-APPROVAL — docs/06 ghi "Duyệt" cho unit_leader và system_admin nhưng chưa nói người duyệt
// cần vai trò gì; đề xuất: có cùng mã quyền.
func (h *Integrations) checkApprover(ctx context.Context, c caller, id string) error {
	if id == c.access.OfficerID {
		return validation("approved_by_officer_id", "người duyệt phải khác người thực hiện")
	}
	if h.Approvers == nil {
		return errors.New("chưa cấu hình tra cứu người duyệt")
	}
	ac, err := h.Approvers.OfficerAccessByID(ctx, id)
	if errors.Is(err, access.ErrOfficerNotFound) {
		return validation("approved_by_officer_id", "không có cán bộ này")
	}
	if err != nil {
		return err
	}
	if !ac.Has(access.PermIntegrationVerboseEnable) {
		return validation("approved_by_officer_id", "người duyệt không có thẩm quyền duyệt ghi tạm nội dung")
	}
	return nil
}

func (h *Integrations) verboseAudit(ctx context.Context, c caller, code, action, label, alertCode string, at time.Time) func(store.VerboseWindow) ([]events.Outbox, error) {
	return func(v store.VerboseWindow) ([]events.Outbox, error) {
		by := c.actor()
		ev, err := events.NewOfficerAuditEntry(ctx, by, events.OfficerAudit{Category: "config_change", Audit: events.Audit{
			ActionCode: action, ActionLabel: label, TargetType: "integration_verbose_window", TargetID: v.ID, TargetLabel: code,
			Result: "success", IsSensitive: true, Details: map[string]any{"endpoint_code": code, "duration_minutes": v.DurationMinutes,
				"approved_by_officer_id": v.ApprovedByOfficerID, "expires_at": ts(v.ExpiresAt), "reason": v.Reason}}}, at)
		if err != nil {
			return nil, err
		}
		// QT-IL3, QT-IL9: cảnh báo bảo mật đi kèm, cùng giao dịch với cửa sổ và bản ghi kiểm toán. Không mang lý do
		// (văn bản tự do) để không lộ dữ liệu cá nhân trong cảnh báo.
		alert, err := events.NewSecurityAlertRaised(ctx, events.SecurityAlert{AlertCode: alertCode, RelatedAuditLogID: ev.AggregateID,
			By: &by, Details: map[string]any{"endpoint_code": code, "window_id": v.ID, "duration_minutes": v.DurationMinutes,
				"approved_by_officer_id": v.ApprovedByOfficerID, "expires_at": ts(v.ExpiresAt)}}, at)
		return []events.Outbox{ev, alert}, err
	}
}

func (h *Integrations) enableVerbose(w http.ResponseWriter, r *http.Request, c caller) {
	ctx := r.Context()
	raw, err := readBody(r, maxTriggerBody)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	in, err := decodeVerbose(raw)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	if err := h.checkApprover(ctx, c, in.ApprovedByOfficerID); err != nil {
		h.fail(ctx, w, c.requestID, "kiểm người duyệt", err)
		return
	}
	code, at := r.PathValue("code"), h.now()
	v, err := h.Store.OpenVerboseWindow(ctx, c.scope(), store.VerboseWindow{EndpointCode: code, EnabledByOfficerID: c.access.OfficerID,
		ApprovedByOfficerID: in.ApprovedByOfficerID, Reason: in.Reason, DurationMinutes: in.DurationMinutes}, at,
		h.verboseAudit(ctx, c, code, "integration.verbose_logging.enable", "Bật ghi tạm nội dung thông điệp",
			events.AlertVerboseLoggingEnabled, at))
	if err != nil {
		h.fail(ctx, w, c.requestID, "bật ghi tạm nội dung", err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": windowView(v)})
}

func (h *Integrations) disableVerbose(w http.ResponseWriter, r *http.Request, c caller) {
	ctx := r.Context()
	code, at := r.PathValue("code"), h.now()
	v, err := h.Store.CloseVerboseWindow(ctx, c.scope(), code, c.access.OfficerID, at,
		h.verboseAudit(ctx, c, code, "integration.verbose_logging.disable", "Tắt ghi tạm nội dung thông điệp",
			events.AlertVerboseLoggingDisabled, at))
	if err != nil {
		h.fail(ctx, w, c.requestID, "tắt ghi tạm nội dung", err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": windowView(v)})
}
