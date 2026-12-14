package adminapi

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"slices"
	"strings"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/anchor"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/resolution"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// Giá trị enum theo db (sync_error_code ở common V001, sync_error_status ở land_parcel V001).
var (
	syncErrorCodes    = []string{"e_mismatch_owner", "e_area_diff", "e_addr_unresolved", "e_treasury_ref", "e_cert_not_found", "e_other"}
	syncErrorStatuses = []string{"open", "investigating", "resolved", "ignored"}
)

// personalDataCodes là mã lỗi có dữ liệu cá nhân trong giá trị đối chiếu (tên, số định danh đã che
// của chủ sử dụng, reconcile.OwnerMismatch).
var personalDataCodes = []string{"e_mismatch_owner"}

var listParams = []string{"endpoint_code", "error_code", "status", "page", "page_size"}

// maxResolveBody giới hạn thân yêu cầu resolve.
const maxResolveBody = 16 << 10

func csvEnum(r *http.Request, name string, allowedValues []string) ([]string, error) {
	raw := r.URL.Query().Get(name)
	if raw == "" {
		return nil, nil
	}
	var out []string
	for _, v := range strings.Split(raw, ",") {
		v = strings.TrimSpace(v)
		if !slices.Contains(allowedValues, v) {
			return nil, validation(name, "giá trị ngoài danh mục: "+v)
		}
		out = append(out, v)
	}
	return out, nil
}

func (h *Handler) listSyncErrors(w http.ResponseWriter, r *http.Request, c caller) {
	for k := range r.URL.Query() {
		if !slices.Contains(listParams, k) {
			apperr.WriteHTTP(w, apperr.New(apperr.ValidationUnknownFilter,
				apperr.WithDetails(apperr.FieldDetail{Field: k, Issue: "tham số không được hỗ trợ"})), c.requestID)
			return
		}
	}
	page, size, err := parsePage(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	codes, err := csvEnum(r, "error_code", syncErrorCodes)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	statuses, err := csvEnum(r, "status", syncErrorStatuses)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	f := store.SyncErrorFilter{EndpointCode: strings.TrimSpace(r.URL.Query().Get("endpoint_code")),
		ErrorCodes: codes, Statuses: statuses, Page: page, PageSize: size}
	rows, total, err := h.Store.ListSyncErrors(r.Context(), c.scope(), f, h.readAudit(r.Context(), c))
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc hàng đợi lỗi đồng bộ", err)
		return
	}
	anchors := h.anchorsFor(r.Context(), rows)
	data := make([]map[string]any, 0, len(rows))
	for _, e := range rows {
		data = append(data, toSyncErrorDTO(e, c.canSeePersonalData(), anchors[e.ID]))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": pageMeta(page, size, total)})
}

func (h *Handler) getSyncError(w http.ResponseWriter, r *http.Request, c caller) {
	id := r.PathValue("id")
	if uuid.Validate(id) != nil {
		apperr.WriteHTTP(w, validation("id", "phải là UUID"), c.requestID)
		return
	}
	e, err := h.Store.GetSyncError(r.Context(), c.scope(), strings.ToLower(id), h.readAudit(r.Context(), c))
	if errors.Is(err, store.ErrNotFound) {
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), c.requestID)
		return
	}
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "đọc bản ghi lỗi đồng bộ", err)
		return
	}
	anchors := h.anchorsFor(r.Context(), []store.SyncError{e})
	writeJSON(w, http.StatusOK, map[string]any{"data": toSyncErrorDTO(e, c.canSeePersonalData(), anchors[e.ID])})
}

// readAudit ghi một bản ghi kiểm toán data_access cho mỗi bản ghi có dữ liệu cá nhân mà cán bộ
// được xem (AC-056), trong cùng giao dịch đọc.
func (h *Handler) readAudit(ctx context.Context, c caller) store.ReadHook {
	if !c.canSeePersonalData() {
		return nil // dữ liệu cá nhân bị che, không có lượt đọc dữ liệu cá nhân
	}
	return func(rows []store.SyncError) ([]events.Outbox, error) {
		var out []events.Outbox
		at := h.now()
		for _, e := range rows {
			if !slices.Contains(personalDataCodes, e.ErrorCode) {
				continue
			}
			ev, err := events.NewOfficerAuditEntry(ctx, c.actor(), events.OfficerAudit{Category: "data_access",
				Audit: events.Audit{ActionCode: "sync_error.read", ActionLabel: "Xem dữ liệu đối chiếu chủ sử dụng của lỗi đồng bộ",
					TargetType: "sync_error_queue", TargetID: e.ID, Result: "success", AdminUnitCode: e.AdminUnitCode,
					IsSensitive: true, Details: map[string]any{"error_code": e.ErrorCode}}}, at)
			if err != nil {
				return nil, err
			}
			out = append(out, ev)
		}
		return out, nil
	}
}

func (h *Handler) resolveSyncError(w http.ResponseWriter, r *http.Request, c caller) {
	ctx := r.Context()
	id := r.PathValue("id")
	if uuid.Validate(id) != nil {
		apperr.WriteHTTP(w, validation("id", "phải là UUID"), c.requestID)
		return
	}
	var req resolution.Request
	body, err := io.ReadAll(io.LimitReader(r.Body, maxResolveBody+1))
	if err != nil || len(body) > maxResolveBody || json.Unmarshal(body, &req) != nil {
		apperr.WriteHTTP(w, validation("body", "phải là đối tượng JSON theo đặc tả, tối đa 16 KiB"), c.requestID)
		return
	}
	at := h.now()
	var decision resolution.Decision
	var previousStatus string
	decide := func(cur store.SyncError) (store.Resolution, error) {
		parcel := ""
		if cur.ParcelID != nil {
			parcel = *cur.ParcelID
		}
		previousStatus = cur.Status
		d, err := resolution.Decide(resolution.Current{ID: cur.ID, ErrorCode: cur.ErrorCode, Status: cur.Status,
			ParcelID: parcel, Candidates: cur.CandidateCodes}, req)
		if err != nil {
			return store.Resolution{}, err
		}
		decision = d
		// Id dòng nhật ký quyết định sinh TRƯỚC câu UPDATE: ghi resolution_audit_log_id cùng câu với
		// phán quyết, làm aggregate_id của audit.entry_recorded và ledger_record.record_id (QT-I9).
		return store.Resolution{Action: d.Action, Status: d.Status, Note: d.Note, AuditLogID: events.NewID()}, nil
	}
	audit := func(u store.SyncError) ([]events.Outbox, error) {
		return resolveAudit(ctx, c, u, decision, previousStatus, at)
	}
	updated, err := h.Store.ResolveSyncError(ctx, c.scope(), strings.ToLower(id), at, decide, audit)
	var fe *resolution.FieldError
	switch {
	case err == nil:
	case errors.Is(err, store.ErrNotFound):
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), c.requestID)
		return
	case errors.As(err, &fe):
		apperr.WriteHTTP(w, validation(fe.Field, fe.Issue), c.requestID)
		return
	case errors.Is(err, resolution.ErrClosed):
		apperr.WriteHTTP(w, apperr.New(apperr.ConflictStaleVersion), c.requestID)
		return
	default:
		h.fail(ctx, w, c.requestID, "ghi phán quyết lỗi đồng bộ", err)
		return
	}
	// Quyết định vừa ghi: sự kiện ghi mốc còn trong hộp thư ra (cùng giao dịch), chưa thể thuộc lô nào.
	writeJSON(w, http.StatusOK, map[string]any{"data": toSyncErrorDTO(updated, c.canSeePersonalData(), anchor.Pending())})
}

// resolveAudit dựng hai sự kiện ghi trong CÙNG giao dịch với phán quyết:
//   - audit.entry_recorded kèm ledger_record sync_error_resolution (docs/09 mục 9.6, QT-LG4b): mọi
//     quyết định xử lý lỗi đồng bộ đều ghi mốc, không có nhánh bỏ qua;
//   - sync.error_resolved (QT-I6, task T2.C2): integration-gateway không sửa bảng của
//     land-parcel-service; land-parcel-service nhận sự kiện và thực hiện QT-I2, QT-I3, QT-I4 trên
//     bản sao thửa đất (confirm_external, select_admin_unit, unlock_parcel).
func resolveAudit(ctx context.Context, c caller, u store.SyncError, d resolution.Decision, previous string, at time.Time) ([]events.Outbox, error) {
	parcel := ""
	if u.ParcelID != nil {
		parcel = *u.ParcelID
	}
	hash, err := resolution.Hash(resolution.Record{SyncErrorID: u.ID, EndpointCode: u.EndpointCode, ErrorCode: u.ErrorCode,
		ParcelID: parcel, Action: d.Action, Status: d.Status, Note: d.Note, AdminUnitCode: d.AdminUnitCode,
		UnlockParcel: d.UnlockParcel, DecidedBy: c.access.OfficerID, DecidedAt: at, Version: u.Version})
	if err != nil {
		return nil, err
	}
	if u.ResolutionAuditLogID == nil || *u.ResolutionAuditLogID == "" {
		return nil, errors.New("bản ghi đã quyết định thiếu resolution_audit_log_id")
	}
	auditLogID := *u.ResolutionAuditLogID
	unit := d.AdminUnitCode
	if unit == "" {
		unit = u.AdminUnitCode
	}
	ev, err := events.NewOfficerAuditEntry(ctx, c.actor(), events.OfficerAudit{
		Category: "data_edit",
		Audit: events.Audit{ActionCode: "sync_error.resolve", ActionLabel: "Quyết định xử lý lệch dữ liệu đồng bộ với hệ thống ngoài",
			TargetType: "sync_error_queue", TargetID: u.ID, Result: "success", AdminUnitCode: unit,
			Details: map[string]any{"error_code": u.ErrorCode, "endpoint_code": u.EndpointCode, "parcel_id": nullable(parcel),
				"resolution_action": d.Action, "previous_status": previous, "status": d.Status,
				"admin_unit_code": nullable(d.AdminUnitCode), "unlock_parcel_requested": d.UnlockParcel,
				"resolution_note": d.Note, "version": u.Version,
				"canonicalization_version": resolution.CanonicalVersion}},
		// Khoá ghi mốc là id dòng nhật ký quyết định, không phải id bản ghi lỗi (docs/09 mục 9.6
		// "Khoá ghi mốc", docs/04 QT-I9, land_parcel V010).
		Ledger: &events.LedgerRecord{RecordType: "sync_error_resolution", RecordID: auditLogID,
			SourceTable: "sync_error_queue", RecordHash: hash},
		AuditLogID: auditLogID,
	}, at)
	if err != nil {
		return nil, err
	}
	ilisID := ""
	if u.IlisParcelID != nil {
		ilisID = *u.IlisParcelID
	}
	resolved, err := events.NewSyncErrorResolved(ctx, c.actor(), events.SyncErrorResolution{SyncErrorID: u.ID,
		ParcelID: parcel, IlisParcelID: ilisID, Action: d.Action, AdminUnitCode: d.AdminUnitCode,
		UnlockParcel: d.UnlockParcel}, at)
	if err != nil {
		return nil, err
	}
	return []events.Outbox{ev, resolved}, nil
}

func nullable(s string) any {
	if s == "" {
		return nil
	}
	return s
}

func strPtr(p *string) any {
	if p == nil {
		return nil
	}
	return *p
}

// toSyncErrorDTO dựng SyncError theo OpenAPI.
//
// CẦN CHỐT: T2.10-SYNC-ERROR-REFS — parcel_code, case_code thuộc land-parcel-service,
// transaction-service; service chỉ có parcel_id, case_id nên trả null (parcel_id trả riêng). resolved_by chỉ có id
// (OfficerRef.full_name, unit_name thuộc identity-service). admin_unit_candidates trả name null
// (AdminUnitRef cho phép, client hiển thị code).
//
// anchor: lô ghi mốc trên lớp primary của quyết định (anchorsFor); nil thì null.
func toSyncErrorDTO(e store.SyncError, personal bool, ref *anchor.Ref) map[string]any {
	pv, ev := any(e.PlatformValue), any(e.ExternalValue)
	if e.PlatformValue == nil {
		pv = nil
	}
	if e.ExternalValue == nil {
		ev = nil
	}
	if !personal && slices.Contains(personalDataCodes, e.ErrorCode) {
		pv, ev = nil, nil // AC-003: che ở tầng truy vấn của service, không gửi xuống trình duyệt
	}
	candidates := make([]map[string]any, 0)
	for _, code := range e.CandidateCodes {
		candidates = append(candidates, map[string]any{"code": code, "name": nil})
	}
	out := map[string]any{
		"id": e.ID, "endpoint_code": e.EndpointCode, "error_code": e.ErrorCode, "error_message": e.ErrorMessage,
		"parcel_code": nil, "case_code": nil, "parcel_id": strPtr(e.ParcelID), "ilis_parcel_id": strPtr(e.IlisParcelID),
		"admin_unit_code": nullable(e.AdminUnitCode), "payment_transaction_id": strPtr(e.PaymentTransactionID),
		"platform_value": pv, "external_value": ev, "occurrence_count": e.OccurrenceCount,
		"first_seen_at": ts(e.FirstSeenAt), "last_seen_at": ts(e.LastSeenAt), "status": e.Status,
		"resolution_action": strPtr(e.ResolutionAction), "resolved_at": tsPtr(e.ResolvedAt),
		"resolution_note": strPtr(e.ResolutionNote), "locked_parcel": e.LockedParcel,
		"admin_unit_candidates": candidates, "anchor": anchorDTO(ref), "version": e.Version,
		"resolution_audit_log_id": strPtr(e.ResolutionAuditLogID),
		// QT-I11 (T2.C8): khác null là yêu cầu đối chiếu của công dân; không trả danh tính công dân.
		"reconcile_request_id": strPtr(e.ReconcileRequestID),
	}
	// resolved_by: OfficerRef hoặc null (T2.C2).
	out["resolved_by"] = nil
	if e.ResolvedBy != nil {
		out["resolved_by"] = map[string]any{"id": *e.ResolvedBy}
	}
	return out
}
