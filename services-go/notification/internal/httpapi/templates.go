package httpapi

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net/http"
	"slices"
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
	CreateTemplate(ctx context.Context, in store.TemplateCreate) (store.TemplateHeader, error)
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
	mux.HandleFunc("POST /api/v1/admin/templates", h.officer(identity.PermTemplateDraft, h.createTemplate))
	mux.HandleFunc("GET /api/v1/admin/templates/{code}", h.officer(identity.PermTemplateRead, h.getTemplate))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/drafts", h.officer(identity.PermTemplateDraft, h.createDraft))
	mux.HandleFunc("PATCH /api/v1/admin/templates/{code}/drafts/{draft_id}", h.officer(identity.PermTemplateDraft, h.updateDraft))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/drafts/{draft_id}/preview", h.officer(identity.PermTemplateDraft, h.previewDraft))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/drafts/{draft_id}/publish", h.officer(identity.PermTemplatePublish, h.publishDraft))
	mux.HandleFunc("POST /api/v1/admin/templates/{code}/versions/{version_no}/withdraw", h.officer(identity.PermTemplatePublish, h.withdrawVersion))
}

// refs dựng OfficerRef (common.yaml): id cộng full_name, unit_name tra một lần qua
// AccessService.BatchGetOfficerNames. Không tra được thì chỉ trả id (client hiển thị "cán bộ").
type refs map[string]identity.OfficerName

func (h *Handler) officerRefs(ctx context.Context, ids ...*string) refs {
	var want []string
	for _, id := range ids {
		if id != nil && *id != "" {
			want = append(want, *id)
		}
	}
	if len(want) == 0 || h.Names == nil {
		return refs{}
	}
	names, err := h.Names.OfficerNames(ctx, want)
	if err != nil {
		h.Logger.WarnContext(ctx, "không tra được tên cán bộ, OfficerRef chỉ có id", slog.String("error", err.Error()))
		return refs{}
	}
	return names
}

func (r refs) ref(id *string) any {
	if id == nil || *id == "" {
		return nil
	}
	out := map[string]any{"id": *id}
	if n, ok := r[strings.ToLower(*id)]; ok {
		if n.FullName != "" {
			out["full_name"] = n.FullName
		}
		if n.UnitName != "" {
			out["unit_name"] = n.UnitName
		}
	}
	return out
}

// templateIDs trả mã cán bộ cần tra cho đầu mục và các phiên bản.
func templateIDs(t store.TemplateHeader, versions []store.TemplateVersion) []*string {
	ids := []*string{t.DraftedBy, t.PublishedBy}
	for i := range versions {
		ids = append(ids, &versions[i].DraftedBy, versions[i].PublishedBy)
	}
	return ids
}

func templateJSON(t store.TemplateHeader, versions []store.TemplateVersion, r refs) map[string]any {
	channels := t.Channels
	if channels == nil {
		channels = []string{}
	}
	out := map[string]any{
		"code": t.Code, "name": t.Name, "kind": "notification_template", "topic": t.Topic, "channels": channels,
		"published_version_no": t.PublishedVersionNo, "published_at": t.PublishedAt,
		"drafted_by": r.ref(t.DraftedBy), "published_by": r.ref(t.PublishedBy),
		"open_draft_id": t.OpenDraftID, "status": t.Status, "version": t.Version,
	}
	if versions != nil {
		vs := make([]map[string]any, 0, len(versions))
		for _, v := range versions {
			vs = append(vs, versionJSON(v, r))
		}
		out["versions"] = vs
	}
	return out
}

// versionJSON theo ContentTemplateVersion (id là draft_id của các tuyến drafts/{draft_id}, kèm
// sample_data). version (khoá lạc quan) cũng trả ở header ETag.
func versionJSON(v store.TemplateVersion, r refs) map[string]any {
	placeholders := v.Placeholders
	if placeholders == nil {
		placeholders = []string{}
	}
	sample := v.SampleData
	if sample == nil {
		sample = map[string]any{}
	}
	return map[string]any{
		"id": v.ID, "version_no": v.VersionNo, "title": v.Title, "body": v.Body, "short_body": v.ShortBody,
		"change_note": v.ChangeNote, "effective_from": v.EffectiveFrom, "placeholders": placeholders,
		"sample_data": sample, "status": v.Status, "drafted_by": r.ref(&v.DraftedBy), "drafted_at": v.DraftedAt,
		"published_by": r.ref(v.PublishedBy), "published_at": v.PublishedAt, "withdrawn_at": v.WithdrawnAt,
		"withdraw_reason": v.WithdrawReason, "version": v.Version,
	}
}

// writeVersion trả một phiên bản kèm OfficerRef đã tra tên.
func (h *Handler) writeVersion(w http.ResponseWriter, r *http.Request, code int, v store.TemplateVersion) {
	w.Header().Set("ETag", strconv.Quote(strconv.Itoa(v.Version)))
	writeJSON(w, code, map[string]any{"data": versionJSON(v, h.officerRefs(r.Context(), &v.DraftedBy, v.PublishedBy))})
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
		err = selfPublishError()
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
	var ids []*string
	for _, t := range hs {
		ids = append(ids, templateIDs(t, nil)...)
	}
	names := h.officerRefs(r.Context(), ids...)
	data := make([]map[string]any, 0, len(hs))
	for _, t := range hs {
		data = append(data, templateJSON(t, nil, names))
	}
	writeJSON(w, http.StatusOK, map[string]any{"data": data, "meta": pageMeta(page, size, total)})
}

// createBody là ContentTemplateCreate.
type createBody struct {
	Code        *string   `json:"code"`
	Name        *string   `json:"name"`
	Topic       *string   `json:"topic"`
	Channels    *[]string `json:"channels"`
	Description *string   `json:"description"`
}

func (b createBody) input() (store.TemplateCreate, error) {
	switch {
	case b.Code == nil || !template.CodePattern.MatchString(*b.Code) || len(*b.Code) > maxCodeLen:
		return store.TemplateCreate{}, fieldError("code", "bắt buộc, dạng ^[a-z][a-z0-9_]*$")
	case b.Name == nil || strings.TrimSpace(*b.Name) == "":
		return store.TemplateCreate{}, fieldError("name", "bắt buộc")
	case b.Topic == nil || !slices.Contains(template.Topics, *b.Topic):
		return store.TemplateCreate{}, fieldError("topic", "bắt buộc, một giá trị của chk_nt_topic")
	case b.Channels == nil || len(*b.Channels) == 0:
		return store.TemplateCreate{}, fieldError("channels", "bắt buộc, ít nhất một kênh")
	}
	seen := map[string]bool{}
	for _, c := range *b.Channels {
		if !slices.Contains(template.Channels, c) || seen[c] {
			return store.TemplateCreate{}, fieldError("channels", "kênh thuộc notification_channel, không trùng")
		}
		seen[c] = true
	}
	return store.TemplateCreate{Code: *b.Code, Name: strings.TrimSpace(*b.Name), Topic: *b.Topic,
		Channels: slices.Clone(*b.Channels), Description: b.Description}, nil
}

// createTemplate tạo phần đầu mẫu thông báo (draft, chưa có phiên bản); nội dung soạn qua
// POST /admin/templates/{code}/drafts. Mã quyền template.draft (task T2.C3).
func (h *Handler) createTemplate(w http.ResponseWriter, r *http.Request, _ caller) {
	var body createBody
	if err := decodeStrict(r, &body, false); err != nil {
		h.fail(w, r, err)
		return
	}
	in, err := body.input()
	if err != nil {
		h.fail(w, r, err)
		return
	}
	t, err := h.Templates.CreateTemplate(r.Context(), in)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": templateJSON(t, nil, refs{})})
}

// maxCodeLen giới hạn độ dài mã mẫu trên đường dẫn.
const maxCodeLen = 100

func validCode(r *http.Request) (string, bool) {
	code := r.PathValue("code")
	return code, template.CodePattern.MatchString(code) && len(code) <= maxCodeLen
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
	writeJSON(w, http.StatusOK, map[string]any{"data": templateJSON(t, vs, h.officerRefs(r.Context(), templateIDs(t, vs)...))})
}

// optString là trường chuỗi được vắng mặt, null hoặc có giá trị (phân biệt "giữ nguyên" với "xoá").
type optString struct {
	set   bool
	value *string
}

func (o *optString) UnmarshalJSON(b []byte) error {
	o.set = true
	if string(bytes.TrimSpace(b)) == "null" {
		o.value = nil
		return nil
	}
	return json.Unmarshal(b, &o.value)
}

// draftBody là TemplateDraftWrite: title, body (minLength 1, không null), short_body, change_note
// (null được), sample_data (đối tượng, giá trị tuỳ ý). Không có placeholders: service tách từ văn
// bản; gửi trường lạ trả 400 (additionalProperties: false).
type draftBody struct {
	Title      optString       `json:"title"`
	Body       optString       `json:"body"`
	ShortBody  optString       `json:"short_body"`
	ChangeNote optString       `json:"change_note"`
	SampleData json.RawMessage `json:"sample_data"`
}

// selfPublishError là lỗi luật hai người soạn và phát hành của tin tức (QT-NW2) và mẫu thông báo (QT-TP2):
// 403 PUBLISH_SELF_APPROVAL_FORBIDDEN, details [{"field":"drafted_by","issue":"same_as_drafter"}] (docs/04 mục 1.5,
// task T4.C3).
func selfPublishError() error {
	return apperr.New(apperr.PublishSelfApprovalForbidden,
		apperr.WithDetails(apperr.FieldDetail{Field: "drafted_by", Issue: "same_as_drafter"}))
}

func fieldError(field, issue string) error {
	return apperr.New(apperr.ValidationFailed, apperr.WithDetails(apperr.FieldDetail{Field: field, Issue: issue}))
}

// input kiểm thân theo lược đồ và đổi sang store.DraftInput; creating đòi title, body.
func (d draftBody) input(creating bool) (store.DraftInput, error) {
	var in store.DraftInput
	for _, f := range []struct {
		name string
		v    optString
		dst  **string
	}{{"title", d.Title, &in.Title}, {"body", d.Body, &in.Body}} {
		switch {
		case !f.v.set && creating:
			return in, fieldError(f.name, "bắt buộc")
		case !f.v.set:
		case f.v.value == nil || *f.v.value == "":
			return in, fieldError(f.name, "không được rỗng hay null")
		default:
			*f.dst = f.v.value
		}
	}
	if d.ShortBody.set {
		empty := ""
		in.ShortBody = &empty
		if d.ShortBody.value != nil {
			if *d.ShortBody.value == "" {
				return in, fieldError("short_body", "không được rỗng; xoá thì gửi null")
			}
			in.ShortBody = d.ShortBody.value
		}
	}
	if d.ChangeNote.set {
		empty := ""
		in.ChangeNote = &empty
		if d.ChangeNote.value != nil {
			in.ChangeNote = d.ChangeNote.value
		}
	}
	if d.SampleData != nil {
		sample, err := decodeSample(d.SampleData)
		if err != nil {
			return in, err
		}
		in.SampleData = &sample
	}
	if !creating && in == (store.DraftInput{}) {
		return in, apperr.New(apperr.ValidationFailed, apperr.WithReason("cần ít nhất một trường"))
	}
	return in, nil
}

// decodeSample đọc sample_data: phải là đối tượng JSON (null, mảng, chuỗi trả 400).
func decodeSample(raw json.RawMessage) (map[string]any, error) {
	var sample map[string]any
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.UseNumber()
	if err := dec.Decode(&sample); err != nil || sample == nil {
		return nil, fieldError("sample_data", "phải là đối tượng JSON")
	}
	return sample, nil
}

// decodeStrict đọc JSON, không nhận trường lạ; thân rỗng được khi allowEmpty.
func decodeStrict(r *http.Request, v any, allowEmpty bool) error {
	return decodeLimited(r, v, allowEmpty, maxBody)
}

// decodeLimited như decodeStrict với giới hạn thân limit byte.
func decodeLimited(r *http.Request, v any, allowEmpty bool, limit int64) error {
	raw, err := io.ReadAll(http.MaxBytesReader(nil, r.Body, limit))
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
	in, err := body.input(true)
	if err != nil {
		h.fail(w, r, err)
		return
	}
	v, err := h.Templates.CreateDraft(r.Context(), code, c.officer.ID, in)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	h.writeVersion(w, r, http.StatusCreated, v)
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
	in, err := body.input(false)
	if err != nil {
		h.fail(w, r, err)
		return
	}
	v, err := h.Templates.UpdateDraft(r.Context(), code, draftID, ifMatch, in)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	h.writeVersion(w, r, http.StatusOK, v)
}

// previewDraft kết xuất thử bản nháp (không ghi, không gửi). Thân tuỳ chọn: sample_data (vắng thì
// dùng sample_data đã lưu), channel (mặc định in_app). Thiếu giá trị cho placeholder trả 422 kèm
// details liệt kê placeholder thiếu.
func (h *Handler) previewDraft(w http.ResponseWriter, r *http.Request, _ caller) {
	code, draftID, ok := h.draftPath(r)
	if !ok {
		h.templateError(w, r, store.ErrNotFound)
		return
	}
	var body struct {
		SampleData json.RawMessage `json:"sample_data"`
		Channel    *string         `json:"channel"`
	}
	if err := decodeStrict(r, &body, true); err != nil {
		h.fail(w, r, err)
		return
	}
	ch := "in_app"
	if body.Channel != nil {
		ch = *body.Channel
	}
	if !slices.Contains(template.Channels, ch) {
		h.fail(w, r, fieldError("channel", "một trong zalo, sms, email, in_app"))
		return
	}
	var sample map[string]any
	if body.SampleData != nil {
		var err error
		if sample, err = decodeSample(body.SampleData); err != nil {
			h.fail(w, r, err)
			return
		}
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
	if sample == nil {
		sample = v.SampleData
	}
	vars, err := template.SampleValues(sample)
	if err != nil {
		h.templateError(w, r, err)
		return
	}
	title, full, missing := v.ToTemplate(t).PreviewChannel(ch, vars, h.Deployment)
	if len(missing) > 0 {
		details := make([]apperr.FieldDetail, 0, len(missing))
		for _, m := range missing {
			details = append(details, apperr.FieldDetail{Field: "sample_data." + m, Issue: "thiếu giá trị cho placeholder"})
		}
		// Dữ liệu mẫu thiếu là lỗi đầu vào: 400 VALIDATION_FAILED, mỗi placeholder thiếu một phần tử details
		// (OpenAPI preview, task T2.C5).
		h.fail(w, r, apperr.New(apperr.ValidationFailed, apperr.WithDetails(details...)))
		return
	}
	writeJSON(w, http.StatusCreated, map[string]any{"data": map[string]any{
		"channel": ch, "title": title, "body": full, "missing_placeholders": missing}})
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
	h.writeVersion(w, r, http.StatusOK, v)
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
	h.writeVersion(w, r, http.StatusOK, v)
}
