package httpapi

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"strconv"
	"strings"
	"time"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/notification/internal/identity"
	"gddd-cantho/services-go/notification/internal/outbox"
	"gddd-cantho/services-go/notification/internal/store"
	"gddd-cantho/services-go/notification/internal/template"
)

// Templates là phần store dùng cho /admin/templates/**.
type Templates interface {
	ListTemplates(ctx context.Context, limit, offset int) ([]store.TemplateHeader, int, error)
	GetTemplate(ctx context.Context, code string) (store.TemplateHeader, []store.TemplateVersion, error)
	GetDraft(ctx context.Context, code, draftID string) (store.TemplateHeader, store.TemplateVersion, error)
	CreateDraft(ctx context.Context, code, officerID string, in store.DraftInput) (store.TemplateVersion, error)
	UpdateDraft(ctx context.Context, code, draftID string, ifMatch int, in store.DraftInput) (store.TemplateVersion, error)
	Publish(ctx context.Context, code, draftID string, by outbox.Officer, effectiveFrom *time.Time, note string, at time.Time) (store.TemplateVersion, error)
	Withdraw(ctx context.Context, code string, versionNo int, by outbox.Officer, reason string, at time.Time) (store.TemplateVersion, error)
}

// maxBody giới hạn thân yêu cầu soạn mẫu.
const maxBody = 64 << 10

// Tuyến theo docs/04 mục 3.19. GET dùng template.read; soạn, sửa, xem thử dùng template.draft;
// phát hành, thu hồi dùng template.publish (QT-TP1, PM-3). Chặn người soạn tự phát hành ở store
// (QT-TP2), không theo vai trò.
func (h *Handler) registerTemplates(mux *http.ServeMux) {
	mux.HandleFunc("GET /api/v1/admin/templates", h.officer(identity.PermTemplateRead, h.listTemplates))
	mux.HandleFunc("GET /api/v1/admin/templates/{code}", h.officer(identity.PermTemplateRead, h.getTemplate))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/drafts", h.officer(identity.PermTemplateDraft, h.createDraft))
	mux.HandleFunc("PATCH /api/v1/admin/templates/{code}/drafts/{draft_id}", h.officer(identity.PermTemplateDraft, h.updateDraft))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/drafts/{draft_id}/preview", h.officer(identity.PermTemplateDraft, h.previewDraft))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/drafts/{draft_id}/publish", h.officer(identity.PermTemplatePublish, h.publishDraft))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/versions/{version_no}/withdraw", h.officer(identity.PermTemplatePublish, h.withdrawVersion))
}

func officerRef(id *string) any {
	if id == nil {
		return nil
	}
	// CẦN CHỐT: T2.4b-OFFICER-REF — full_name, unit_name của OfficerRef cần tra identity-service;
	// AccessService chưa có RPC trả nhãn cán bộ. Tạm chỉ trả id.
	return map[string]any{"id": *id}
}

func templateJSON(h store.TemplateHeader, versions []store.TemplateVersion) map[string]any {
	channels := h.Channels
	if channels == nil {
		channels = []string{}
	}
	out := map[string]any{
		"code": h.Code, "name": h.Name, "kind": "notification_template", "topic": h.Topic, "channels": channels,
		"published_version_no": h.PublishedVersionNo, "published_at": h.PublishedAt,
		"drafted_by": officerRef(h.DraftedBy), "published_by": officerRef(h.PublishedBy),
		"open_draft_id": h.OpenDraftID, "status": h.Status, "version": h.Version,
	}
	if versions != nil {
		vs := make([]map[string]any, 0, len(versions))
		for _, v := range versions {
			vs = append(vs, versionJSON(v))
		}
		out["versions"] = vs
	}
	return out
}

// versionJSON theo ContentTemplateVersion; thêm id (mã bản nháp cho các tuyến drafts/{draft_id}).
func versionJSON(v store.TemplateVersion) map[string]any {
	placeholders := v.Placeholders
	if placeholders == nil {
		placeholders = []string{}
	}
	return map[string]any{
		"id": v.ID, "version_no": v.VersionNo, "title": v.Title, "body": v.Body, "short_body": v.ShortBody,
		"change_note": v.ChangeNote, "effective_from": v.EffectiveFrom, "placeholders": placeholders,
		"sample_data": v.SampleData, "status": v.Status, "drafted_by": officerRef(&v.DraftedBy), "drafted_at": v.DraftedAt,
		"published_by": officerRef(v.PublishedBy), "published_at": v.PublishedAt, "withdrawn_at": v.WithdrawnAt,
		"withdraw_reason": v.WithdrawReason, "version": v.Version,
	}
}

// templateError ánh xạ lỗi store sang mã lỗi docs/04.
func (h *Handler) templateError(w http.ResponseWriter, r *http.Request, err error) {
	var od *store.OpenDraftError
	var iu *store.InUseError
	switch {
	case errors.Is(err, store.ErrNotFound):
		err = apperr.New(apperr.NotFound)
	case errors.As(err, &od):
		err = apperr.New(apperr.ConflictDuplicate, apperr.WithDetails(apperr.FieldDetail{Field: "draft_id",
			Issue: "Mẫu đã có bản nháp đang mở", Value: od.DraftID}))
	case errors.Is(err, store.ErrStaleVersion):
		err = apperr.New(apperr.ConflictStaleVersion)
	case errors.Is(err, store.ErrSelfPublish):
		err = apperr.New(apperr.PublishSelfApprovalForbidden)
	case errors.Is(err, store.ErrNotDraft), errors.Is(err, store.ErrNotPublished):
		err = apperr.New(apperr.CaseInvalidTransition, apperr.WithReason(err.Error()))
	case errors.As(err, &iu):
		err = apperr.New(apperr.CaseInvalidTransition, apperr.WithReason(iu.Error()),
			apperr.WithDetails(apperr.FieldDetail{Field: "pending_notifications", Issue: iu.Error(), Value: iu.Pending}))
	case template.IsDataError(err):
		err = apperr.New(apperr.ValidationFailed, apperr.WithReason(err.Error()))
	}
	h.fail(w, r, err)
}

func (h *Handler) listTemplates(w http.ResponseWriter, r *http.Request, _ caller) {
	page, size, ok := paging(r)
	if !ok {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithReason("page ≥ 1, page_size 1–100")))
		return
	}
	hs, total, err := h.Templates.ListTemplates(r.Context(), size, (page-1)*size)
	if err != nil {
		h.fail(w, r, err)
		return
	}
	data := make([]map[string]any, 0, len(hs))
	for _, t := range hs {
		data = append(data, templateJSON(t, nil))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": pageMeta(page, size, total)})
}

func validCode(r *http.Request) (string, bool) {
	code := r.PathValue("code")
	return code, template.CodePattern.MatchString(code) && len(code) <= 100
}

func (h *Handler) getTemplate(w http.ResponseWriter, r *http.Request, _ caller) {
	code, ok := validCode(r)
	if !ok {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	t, vs, err := h.Templates.GetTemplate(r.Context(), code)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	if vs == nil {
		vs = []store.TemplateVersion{}
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": templateJSON(t, vs)})
}

// draftBody là thân yêu cầu soạn bản nháp; tên trường theo notification_template_version.
type draftBody struct {
	Title        *string            `json:"title"`
	Body         *string            `json:"body"`
	ShortBody    *string            `json:"short_body"`
	Placeholders *[]string          `json:"placeholders"`
	SampleData   *map[string]string `json:"sample_data"`
	ChangeNote   *string            `json:"change_note"`
}

func (d draftBody) input() store.DraftInput {
	return store.DraftInput{Title: d.Title, Body: d.Body, ShortBody: d.ShortBody, Placeholders: d.Placeholders,
		SampleData: d.SampleData, ChangeNote: d.ChangeNote}
}

// decodeStrict đọc JSON, không nhận trường lạ; thân rỗng được khi allowEmpty.
func decodeStrict(r *http.Request, v any, allowEmpty bool) error {
	raw, err := io.ReadAll(http.MaxBytesReader(nil, r.Body, maxBody))
	if err != nil {
		return apperr.New(apperr.ValidationFailed, apperr.WithReason("thân yêu cầu quá lớn hoặc không đọc được"))
	}
	if len(bytes.TrimSpace(raw)) == 0 {
		if allowEmpty {
			return nil
		}
		return apperr.New(apperr.ValidationFailed, apperr.WithReason("thiếu thân yêu cầu"))
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err := dec.Decode(v); err != nil {
		return apperr.New(apperr.ValidationFailed, apperr.WithReason("thân yêu cầu sai dạng: "+err.Error()))
	}
	return nil
}

func (h *Handler) createDraft(w http.ResponseWriter, r *http.Request, c caller) {
	code, ok := validCode(r)
	if !ok {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	var body draftBody
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	if body.Title == nil || body.Body == nil {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: "title, body", Issue: "bắt buộc"})))
		return
	}
	v, err := h.Templates.CreateDraft(r.Context(), code, c.officer.ID, body.input())
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	w.Header().Set("ETag", strconv.Quote(strconv.Itoa(v.Version)))
	writeJSON(w, http.StatusCreated, map[string]any{"data": versionJSON(v)})
}

// parseIfMatch nhận "3", "\"3\"" hoặc W/"3".
func parseIfMatch(s string) (int, bool) {
	s = strings.TrimPrefix(strings.TrimSpace(s), "W/")
	s = strings.Trim(s, `"`)
	n, err := strconv.Atoi(s)
	return n, err == nil && n >= 1
}

func (h *Handler) draftPath(r *http.Request) (code, draftID string, ok bool) {
	code, ok = validCode(r)
	draftID = r.PathValue("draft_id")
	return code, draftID, ok && uuid.Validate(draftID) == nil
}

func (h *Handler) updateDraft(w http.ResponseWriter, r *http.Request, _ caller) {
	code, draftID, ok := h.draftPath(r)
	if !ok {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	ifMatch, ok := parseIfMatch(r.Header.Get("If-Match"))
	if !ok {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: "If-Match", Issue: "bắt buộc, là version của bản nháp"})))
		return
	}
	var body draftBody
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	v, err := h.Templates.UpdateDraft(r.Context(), code, draftID, ifMatch, body.input())
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	w.Header().Set("ETag", strconv.Quote(strconv.Itoa(v.Version)))
	writeJSON(w, http.StatusOK, map[string]any{"data": versionJSON(v)})
}

func (h *Handler) previewDraft(w http.ResponseWriter, r *http.Request, _ caller) {
	code, draftID, ok := h.draftPath(r)
	if !ok {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	var body struct {
		SampleData map[string]string `json:"sample_data"`
	}
	if err := decodeStrict(r, &body, true); err != nil {
		h.fail(w, r, err)
		return
	}
	t, v, err := h.Templates.GetDraft(r.Context(), code, draftID)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	if v.Status != template.StatusDraft {
		h.templateError(w, r, store.ErrNotDraft)
		return
	}
	sample := body.SampleData
	if sample == nil {
		sample = v.SampleData
	}
	title, full, short, err := v.ToTemplate(t).Preview(sample)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	out := map[string]any{"title": title, "body": full, "short_body": nil, "channels": t.Channels}
	if v.ShortBody != nil {
		out["short_body"] = short
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": out})
}

// by dựng tác nhân kiểm toán. Nhãn lấy từ claim name/preferred_username của token.
func (c caller) by() outbox.Officer {
	label := c.principal.Name
	if label == "" {
		label = "Cán bộ"
	}
	return outbox.Officer{ID: c.officer.ID, Label: label, RoleCode: c.officer.PrimaryRole(), SessionID: c.principal.SessionID}
}

func (h *Handler) publishDraft(w http.ResponseWriter, r *http.Request, c caller) {
	code, draftID, ok := h.draftPath(r)
	if !ok {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	var body struct {
		EffectiveFrom *time.Time `json:"effective_from"`
		PublishNote   *string    `json:"publish_note"`
	}
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	at := h.now()
	// Không phát hành hồi tố: effective_from trước thời điểm phát hành làm sai lịch sử thông báo
	// đã gửi (đề xuất của task T2.4b).
	if body.EffectiveFrom != nil && body.EffectiveFrom.Before(at.Add(-time.Minute)) {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: "effective_from",
			Issue: "không được trước thời điểm phát hành"})))
		return
	}
	note := ""
	if body.PublishNote != nil {
		note = strings.TrimSpace(*body.PublishNote)
	}
	v, err := h.Templates.Publish(r.Context(), code, draftID, c.by(), body.EffectiveFrom, note, at)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": versionJSON(v)})
}

func (h *Handler) withdrawVersion(w http.ResponseWriter, r *http.Request, c caller) {
	code, ok := validCode(r)
	n, err := strconv.Atoi(r.PathValue("version_no"))
	if !ok || err != nil || n < 1 {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	var body struct {
		Reason *string `json:"reason"`
	}
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	if body.Reason == nil || strings.TrimSpace(*body.Reason) == "" {
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: "reason", Issue: "bắt buộc nêu lý do"})))
		return
	}
	v, err := h.Templates.Withdraw(r.Context(), code, n, c.by(), strings.TrimSpace(*body.Reason), h.now())
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": versionJSON(v)})
}
