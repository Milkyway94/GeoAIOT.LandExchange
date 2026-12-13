package adminapi

import (
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"slices"
	"strconv"
	"strings"
	"unicode/utf8"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/apperr/pgerr"
	"gddd-cantho/services-go/blockchain/internal/access"
	"gddd-cantho/services-go/blockchain/internal/ingest"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// Miền giá trị lấy đúng từ contracts/openapi (SecurityAlert.severity) và db/blockchain V004 (chk_sar_outcome).
var (
	alertSeverities = []string{"info", "warning", "critical"}
	alertOutcomes   = []string{"false_positive", "handled", "escalated"}
)

const (
	maxNoteRunes   = 2000
	maxAckBodySize = 16 << 10
)

// alertScope là phạm vi của security.alert.read (docs/06 mục 2.4): quản trị hệ thống "Có" (toàn thành
// phố), lãnh đạo đơn vị "Phạm vi". Cảnh báo không mang admin_unit_code chỉ người xem toàn thành phố thấy;
// có mã thì người có phạm vi chứa mã đó cũng thấy (docs/09 mục 9.5, "Địa bàn của cảnh báo", T2.C5).
func (c caller) alertScope() (store.AuditScope, bool) {
	if !c.access.Has(access.PermSecurityAlertRead) {
		return store.AuditScope{}, false
	}
	return store.AuditScope{All: c.access.IsCityWide || c.access.HasUnscopedRole, AdminUnits: c.access.AdminUnitCodes}, true
}

func parseAlertFilter(r *http.Request) (store.AlertFilter, error) {
	if err := onlyParams(r, "reviewed", "severity", "alert_code", "occurred_from", "occurred_to", "cursor", "limit"); err != nil {
		return store.AlertFilter{}, err
	}
	q := r.URL.Query()
	f := store.AlertFilter{Limit: defaultLimit, AlertCode: optString(q, "alert_code")}
	var err error
	if v := first(q, "reviewed"); v != "" {
		b, err := strconv.ParseBool(v)
		if err != nil || (v != "true" && v != "false") {
			return f, validation("reviewed", "true hoặc false")
		}
		f.Reviewed = &b
	}
	if v := optString(q, "severity"); v != nil {
		if !slices.Contains(alertSeverities, *v) {
			return f, validation("severity", "một trong info, warning, critical")
		}
		f.Severity = v
	}
	if f.From, err = optTime(q, "occurred_from"); err != nil {
		return f, err
	}
	if f.To, err = optTime(q, "occurred_to"); err != nil {
		return f, err
	}
	if v := first(q, "limit"); v != "" {
		if f.Limit, err = strconv.Atoi(v); err != nil || f.Limit < 1 || f.Limit > maxLimit {
			return f, validation("limit", "số nguyên từ 1 đến 100")
		}
	}
	if v := first(q, "cursor"); v != "" {
		if f.After, err = decodeCursor(v); err != nil {
			return f, err
		}
	}
	return f, nil
}

func (h *Handler) listSecurityAlerts(w http.ResponseWriter, r *http.Request, c caller) {
	sc, ok := c.alertScope()
	if !ok {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	f, err := parseAlertFilter(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	ctx := r.Context()
	alerts, more, err := h.Store.ListSecurityAlerts(ctx, sc, f)
	if err != nil {
		h.fail(ctx, w, c.requestID, "đọc cảnh báo bảo mật", err)
		return
	}
	names := h.reviewerNames(r, alerts...)
	data := make([]map[string]any, 0, len(alerts))
	for _, a := range alerts {
		data = append(data, alertDTO(a, names))
	}
	if err := h.logRead(r, c, actionAlertsRead, nil, map[string]any{"filters": queryDetails(r), "result_count": len(alerts)}); err != nil {
		h.fail(ctx, w, c.requestID, "ghi nhật ký lần đọc cảnh báo bảo mật", err)
		return
	}
	meta := map[string]any{"limit": f.Limit, "next_cursor": nil}
	if more && len(alerts) > 0 {
		meta["next_cursor"] = encodeCursor(alerts[len(alerts)-1].AuditEntry)
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": meta})
}

type ackBody struct {
	Outcome *string `json:"outcome"`
	Note    *string `json:"note"`
}

func parseAck(r *http.Request) (store.AlertAck, error) {
	dec := json.NewDecoder(io.LimitReader(r.Body, maxAckBodySize))
	dec.DisallowUnknownFields()
	var b ackBody
	if err := dec.Decode(&b); err != nil {
		return store.AlertAck{}, validation("body", "JSON đối tượng gồm outcome, note; không nhận trường lạ")
	}
	if dec.More() {
		return store.AlertAck{}, validation("body", "chỉ một đối tượng JSON")
	}
	if b.Outcome == nil || !slices.Contains(alertOutcomes, *b.Outcome) {
		return store.AlertAck{}, validation("outcome", "một trong false_positive, handled, escalated")
	}
	if b.Note == nil || strings.TrimSpace(*b.Note) == "" || utf8.RuneCountInString(*b.Note) > maxNoteRunes {
		return store.AlertAck{}, validation("note", "bắt buộc, không rỗng, tối đa 2000 ký tự")
	}
	return store.AlertAck{Outcome: *b.Outcome, Note: *b.Note}, nil
}

// acknowledgeAlert ghi nhận đã xem một cảnh báo: một dòng security_alert_review (bất biến) và dòng
// audit_log data_access trong cùng giao dịch. Ghi lần hai: 409. Không xoá, không ẩn cảnh báo.
func (h *Handler) acknowledgeAlert(w http.ResponseWriter, r *http.Request, c caller) {
	sc, ok := c.alertScope()
	if !ok {
		apperr.WriteHTTP(w, apperr.New(apperr.PermissionDenied), c.requestID)
		return
	}
	if err := onlyParams(r); err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	id := r.PathValue("id")
	if !uuidRe.MatchString(id) {
		apperr.WriteHTTP(w, validation("id", "phải là UUID"), c.requestID)
		return
	}
	id = strings.ToLower(id)
	ack, err := parseAck(r)
	if err != nil {
		apperr.WriteHTTP(w, err, c.requestID)
		return
	}
	ack.AuditLogID, ack.ReviewedBy = id, c.access.OfficerID
	// Ghi chú tự do không vào details của dòng nhật ký (có thể chứa dữ liệu cá nhân); chỉ kết luận.
	row, err := h.readRow(r, c, actionAlertAcknowledge, &id, map[string]any{"outcome": ack.Outcome})
	if err != nil {
		h.fail(r.Context(), w, c.requestID, "dựng nhật ký ghi nhận cảnh báo", err)
		return
	}
	ctx := r.Context()
	al, err := h.Store.AcknowledgeAlert(ctx, sc, ack, row)
	if errors.Is(err, store.ErrNotFound) {
		apperr.WriteHTTP(w, apperr.New(apperr.NotFound), c.requestID)
		return
	}
	if e, ok := pgerr.Translate(err); ok {
		// 23505 uq_sar_audit: cảnh báo đã có ghi nhận → 409 CONFLICT_DUPLICATE (docs/04 mục 1.5).
		h.fail(ctx, w, c.requestID, "ghi nhận cảnh báo", e)
		return
	}
	if err != nil {
		h.fail(ctx, w, c.requestID, "ghi nhận cảnh báo", err)
		return
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": alertDTO(al, h.reviewerNames(r, al))})
}

// reviewerNames lấy họ tên người ghi nhận qua identity-service; lỗi thì chỉ trả id (OfficerRef).
func (h *Handler) reviewerNames(r *http.Request, alerts ...store.SecurityAlert) map[string]access.OfficerName {
	var ids []string
	for _, a := range alerts {
		if a.Review != nil && !slices.Contains(ids, a.Review.ReviewedBy) {
			ids = append(ids, a.Review.ReviewedBy)
		}
	}
	if len(ids) == 0 {
		return nil
	}
	names, err := h.Access.OfficerNames(r.Context(), ids)
	if err != nil {
		h.Logger.WarnContext(r.Context(), "không lấy được họ tên người ghi nhận cảnh báo", "err", err)
		return nil
	}
	return names
}

type alertDetails struct {
	Severity     string  `json:"severity"`
	ClientIPHash *string `json:"client_ip_hash"`
}

// alertDTO dựng SecurityAlert. Không có IP dạng rõ: chỉ client_ip_hash của bên phát.
func alertDTO(a store.SecurityAlert, names map[string]access.OfficerName) map[string]any {
	code := strings.TrimPrefix(a.ActionCode, store.AlertActionPrefix)
	spec, known := ingest.SpecOf(code)
	var d alertDetails
	_ = json.Unmarshal(a.Details, &d)
	if !slices.Contains(alertSeverities, d.Severity) {
		d.Severity = spec.Severity
	}
	var detail any
	if known {
		detail = spec.Detail
	}
	out := map[string]any{"id": a.ID, "alert_code": code, "title": a.ActionLabel, "detail": detail,
		"severity": d.Severity, "occurred_at": ts(a.OccurredAt), "actor_label": a.ActorLabel,
		"source_service": a.SourceService, "admin_unit_code": a.AdminUnitCode, "client_ip_hash": d.ClientIPHash,
		"review": nil}
	if rv := a.Review; rv != nil {
		ref := map[string]any{"id": rv.ReviewedBy}
		if n, ok := names[rv.ReviewedBy]; ok {
			ref["full_name"], ref["unit_name"] = n.FullName, n.UnitName
		}
		out["review"] = map[string]any{"reviewed_by": ref, "reviewed_at": ts(rv.ReviewedAt), "outcome": rv.Outcome,
			"note": rv.Note}
	}
	return out
}
