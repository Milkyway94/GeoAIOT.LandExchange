package store

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/apperr/pgerr"
	"gddd-cantho/services-go/notification/internal/outbox"
	"gddd-cantho/services-go/notification/internal/template"
)

// Lỗi nghiệp vụ của mẫu thông báo (httpapi ánh xạ sang mã lỗi docs/04 mục 3.19).
var (
	// ErrNotDraft: sửa hoặc phát hành một phiên bản không còn là bản nháp (QT-TP4).
	ErrNotDraft = errors.New("phiên bản không còn là bản nháp")
	// ErrNotPublished: thu hồi một phiên bản không ở trạng thái published.
	ErrNotPublished = errors.New("phiên bản không ở trạng thái đã phát hành")
	// ErrSelfPublish: người phát hành là người soạn bản nháp (QT-TP2).
	ErrSelfPublish = errors.New("người phát hành là người soạn bản nháp")
	// ErrStaleVersion: If-Match không khớp version của bản nháp.
	ErrStaleVersion = errors.New("bản nháp đã bị sửa bởi người khác")
)

// OpenDraftError: mẫu đã có bản nháp mở (QT-TP6).
type OpenDraftError struct{ DraftID string }

func (e *OpenDraftError) Error() string { return "mẫu đã có bản nháp đang mở " + e.DraftID }

// InUseError: thu hồi phiên bản còn thông báo chờ gửi (QT-TP8).
type InUseError struct{ Pending int }

func (e *InUseError) Error() string {
	return fmt.Sprintf("còn %d thông báo chờ gửi dùng phiên bản này", e.Pending)
}

// TemplateHeader là một dòng notification_template kèm bản nháp đang mở.
type TemplateHeader struct {
	Code               string
	Name               string
	Topic              string
	Channels           []string
	Description        *string
	Status             string
	PublishedVersionNo *int
	PublishedAt        *time.Time
	// PublishedBy, DraftedBy: của phiên bản đang phát hành; rỗng khi chưa có.
	PublishedBy *string
	DraftedBy   *string
	OpenDraftID *string
	Version     int
}

// TemplateVersion là một dòng notification_template_version.
type TemplateVersion struct {
	ID             string
	Code           string
	VersionNo      int
	Title          string
	Body           string
	ShortBody      *string
	Placeholders   []string
	SampleData     map[string]any
	Status         string
	ChangeNote     *string
	DraftedBy      string
	DraftedAt      time.Time
	PublishedBy    *string
	PublishedAt    *time.Time
	EffectiveFrom  *time.Time
	WithdrawnBy    *string
	WithdrawnAt    *time.Time
	WithdrawReason *string
	Version        int
}

// ToTemplate đổi sang template.Version với thông tin đầu mục.
func (v TemplateVersion) ToTemplate(h TemplateHeader) template.Version {
	out := template.Version{ID: v.ID, Code: v.Code, VersionNo: v.VersionNo, Status: v.Status, Topic: h.Topic,
		Channels: h.Channels, Placeholders: v.Placeholders, Title: v.Title, Body: v.Body}
	if v.ShortBody != nil {
		out.ShortBody = *v.ShortBody
	}
	if v.EffectiveFrom != nil {
		out.EffectiveFrom = *v.EffectiveFrom
	}
	return out
}

// DraftInput là nội dung bản nháp (TemplateDraftWrite). Trường nil khi sửa thì giữ nguyên.
// placeholders không có ở đây: service tách từ title, body, short_body (task T2.C3).
type DraftInput struct {
	Title      *string
	Body       *string
	ShortBody  *string // "" = NULL
	SampleData *map[string]any
	ChangeNote *string // "" = NULL
}

// TemplateCreate là thân POST /admin/templates (ContentTemplateCreate).
type TemplateCreate struct {
	Code        string
	Name        string
	Topic       string
	Channels    []string
	Description *string
}

const headerColumns = `t.code, t.name, t.topic, t.channels::text[], t.description, t.status::text, t.published_version_no,
	t.published_at, pv.published_by_officer_id::text, pv.drafted_by_officer_id::text, d.id::text, t.version`

const headerFrom = `notification.notification_template t
	LEFT JOIN notification.notification_template_version pv
	  ON pv.template_code = t.code AND pv.version_no = t.published_version_no
	LEFT JOIN notification.notification_template_version d ON d.template_code = t.code AND d.status = 'draft'`

func scanHeader(row pgx.Row) (TemplateHeader, error) {
	var h TemplateHeader
	err := row.Scan(&h.Code, &h.Name, &h.Topic, &h.Channels, &h.Description, &h.Status, &h.PublishedVersionNo,
		&h.PublishedAt, &h.PublishedBy, &h.DraftedBy, &h.OpenDraftID, &h.Version)
	return h, err
}

const versionColumns = `id::text, template_code, version_no, title, body, short_body, placeholders, sample_data, status::text,
	change_note, drafted_by_officer_id::text, drafted_at, published_by_officer_id::text, published_at, effective_from,
	withdrawn_by_officer_id::text, withdrawn_at, withdraw_reason, version`

func scanVersion(row pgx.Row) (TemplateVersion, error) {
	var v TemplateVersion
	var sample []byte
	err := row.Scan(&v.ID, &v.Code, &v.VersionNo, &v.Title, &v.Body, &v.ShortBody, &v.Placeholders, &sample, &v.Status,
		&v.ChangeNote, &v.DraftedBy, &v.DraftedAt, &v.PublishedBy, &v.PublishedAt, &v.EffectiveFrom,
		&v.WithdrawnBy, &v.WithdrawnAt, &v.WithdrawReason, &v.Version)
	if err != nil {
		return v, err
	}
	v.SampleData = map[string]any{}
	if len(sample) > 0 {
		dec := json.NewDecoder(bytes.NewReader(sample))
		dec.UseNumber()
		if err := dec.Decode(&v.SampleData); err != nil {
			return v, fmt.Errorf("đọc sample_data: %w", err)
		}
	}
	return v, nil
}

func (s *Store) header(ctx context.Context, q pgx.Tx, code string, lock bool) (TemplateHeader, error) {
	var row pgx.Row
	if lock {
		// Khoá đầu mục trước khi đọc kèm bảng nối (FOR UPDATE không dùng được với LEFT JOIN phía rỗng).
		if _, err := q.Exec(ctx, `SELECT 1 FROM notification.notification_template WHERE code = $1 FOR UPDATE`, code); err != nil {
			return TemplateHeader{}, fmt.Errorf("khoá mẫu: %w", err)
		}
	}
	sql := `SELECT ` + headerColumns + ` FROM ` + headerFrom + ` WHERE t.code = $1`
	if q != nil {
		row = q.QueryRow(ctx, sql, code)
	} else {
		row = s.pool.QueryRow(ctx, sql, code)
	}
	h, err := scanHeader(row)
	if errors.Is(err, pgx.ErrNoRows) {
		return TemplateHeader{}, ErrNotFound
	}
	if err != nil {
		return TemplateHeader{}, fmt.Errorf("đọc mẫu: %w", err)
	}
	return h, nil
}

func (s *Store) versions(ctx context.Context, code string, includeDraft bool) ([]TemplateVersion, error) {
	sql := `SELECT ` + versionColumns + ` FROM notification.notification_template_version WHERE template_code = $1`
	if !includeDraft {
		sql += ` AND status <> 'draft'`
	}
	rows, err := s.pool.Query(ctx, sql+` ORDER BY version_no DESC`, code)
	if err != nil {
		return nil, fmt.Errorf("đọc phiên bản mẫu: %w", err)
	}
	defer rows.Close()
	var out []TemplateVersion
	for rows.Next() {
		v, err := scanVersion(rows)
		if err != nil {
			return nil, fmt.Errorf("đọc phiên bản mẫu: %w", err)
		}
		out = append(out, v)
	}
	return out, rows.Err()
}

// ResolveTemplate chọn phiên bản dùng để gửi (template.Pick). Mẫu không có: ErrUnknownTemplate.
func (s *Store) ResolveTemplate(ctx context.Context, code string, pinned int, at time.Time) (template.Version, error) {
	h, err := s.header(ctx, nil, code, false)
	if errors.Is(err, ErrNotFound) {
		return template.Version{}, fmt.Errorf("%w: %s", template.ErrUnknownTemplate, code)
	}
	if err != nil {
		return template.Version{}, err
	}
	vs, err := s.versions(ctx, code, false)
	if err != nil {
		return template.Version{}, err
	}
	tv := make([]template.Version, 0, len(vs))
	for _, v := range vs {
		tv = append(tv, v.ToTemplate(h))
	}
	if len(tv) == 0 {
		return template.Version{}, fmt.Errorf("%w: %s chưa có phiên bản phát hành", template.ErrVersionNotUsable, code)
	}
	return template.Pick(code, tv, pinned, at)
}

// TemplateTopic trả topic và kênh của mẫu (để lọc theo lựa chọn của công dân).
func (s *Store) TemplateTopic(ctx context.Context, code string) (string, []string, error) {
	h, err := s.header(ctx, nil, code, false)
	if errors.Is(err, ErrNotFound) {
		return "", nil, fmt.Errorf("%w: %s", template.ErrUnknownTemplate, code)
	}
	return h.Topic, h.Channels, err
}

// ListTemplates trả các mẫu thông báo theo mã, kèm tổng số.
func (s *Store) ListTemplates(ctx context.Context, limit, offset int) ([]TemplateHeader, int, error) {
	var total int
	if err := s.pool.QueryRow(ctx, `SELECT count(*) FROM notification.notification_template`).Scan(&total); err != nil {
		return nil, 0, fmt.Errorf("đếm mẫu: %w", err)
	}
	rows, err := s.pool.Query(ctx, `SELECT `+headerColumns+` FROM `+headerFrom+` ORDER BY t.code LIMIT $1 OFFSET $2`, limit, offset)
	if err != nil {
		return nil, 0, fmt.Errorf("đọc mẫu: %w", err)
	}
	defer rows.Close()
	out := []TemplateHeader{}
	for rows.Next() {
		h, err := scanHeader(rows)
		if err != nil {
			return nil, 0, fmt.Errorf("đọc mẫu: %w", err)
		}
		out = append(out, h)
	}
	return out, total, rows.Err()
}

// GetTemplate trả đầu mục và mọi phiên bản (kể cả bản nháp), mới nhất trước.
func (s *Store) GetTemplate(ctx context.Context, code string) (TemplateHeader, []TemplateVersion, error) {
	h, err := s.header(ctx, nil, code, false)
	if err != nil {
		return TemplateHeader{}, nil, err
	}
	vs, err := s.versions(ctx, code, true)
	return h, vs, err
}

// GetDraft trả bản nháp draftID của mẫu code cùng đầu mục.
func (s *Store) GetDraft(ctx context.Context, code, draftID string) (TemplateHeader, TemplateVersion, error) {
	h, err := s.header(ctx, nil, code, false)
	if err != nil {
		return TemplateHeader{}, TemplateVersion{}, err
	}
	v, err := scanVersion(s.pool.QueryRow(ctx, `SELECT `+versionColumns+` FROM notification.notification_template_version
		WHERE id = $1::uuid AND template_code = $2`, draftID, code))
	if errors.Is(err, pgx.ErrNoRows) {
		return TemplateHeader{}, TemplateVersion{}, ErrNotFound
	}
	if err != nil {
		return TemplateHeader{}, TemplateVersion{}, fmt.Errorf("đọc bản nháp: %w", err)
	}
	return h, v, nil
}

func strOr(p *string, def string) string {
	if p != nil {
		return *p
	}
	return def
}

// apply ghép DraftInput lên nội dung hiện có rồi kiểm.
func apply(h TemplateHeader, cur TemplateVersion, in DraftInput) (TemplateVersion, error) {
	out := cur
	out.Title = strOr(in.Title, cur.Title)
	out.Body = strOr(in.Body, cur.Body)
	if in.ShortBody != nil {
		out.ShortBody = nil
		if *in.ShortBody != "" {
			sb := *in.ShortBody
			out.ShortBody = &sb
		}
	}
	short := ""
	if out.ShortBody != nil {
		short = *out.ShortBody
	}
	out.Placeholders = template.ExtractPlaceholders(out.Title, out.Body, short)
	if in.SampleData != nil {
		out.SampleData = *in.SampleData
	}
	if out.SampleData == nil {
		out.SampleData = map[string]any{}
	}
	if in.ChangeNote != nil {
		out.ChangeNote = nil
		if *in.ChangeNote != "" {
			cn := *in.ChangeNote
			out.ChangeNote = &cn
		}
	}
	tv := out.ToTemplate(h)
	if err := template.ValidateContent(tv, h.Channels); err != nil {
		return out, err
	}
	return out, template.ValidateSample(out.SampleData)
}

// isDuplicate cho biết err là vi phạm ràng buộc duy nhất (pgerr: 23505 → CONFLICT_DUPLICATE).
func isDuplicate(err error) bool {
	e, ok := pgerr.Translate(err)
	return ok && e.Code == apperr.ConflictDuplicate
}

// CreateTemplate tạo phần đầu một mẫu thông báo ở trạng thái draft, chưa có phiên bản (POST
// /admin/templates, task T2.C3). Trùng code: apperr CONFLICT_DUPLICATE kèm trường code.
func (s *Store) CreateTemplate(ctx context.Context, in TemplateCreate) (TemplateHeader, error) {
	if err := template.ValidateHeader(in.Code, in.Name, in.Topic, in.Channels); err != nil {
		return TemplateHeader{}, err
	}
	_, err := s.pool.Exec(ctx, `INSERT INTO notification.notification_template (code, name, topic, channels, description)
		VALUES ($1, $2, $3, $4::text[]::common.notification_channel[], $5)`, in.Code, in.Name, in.Topic, in.Channels, in.Description)
	if isDuplicate(err) {
		return TemplateHeader{}, apperr.New(apperr.ConflictDuplicate, apperr.WithCause(err),
			apperr.WithDetails(apperr.FieldDetail{Field: "code", Issue: "Mã mẫu đã có", Value: in.Code}))
	}
	if err != nil {
		return TemplateHeader{}, wrapTemplateErr("tạo mẫu", err)
	}
	return s.header(ctx, nil, in.Code, false)
}

// CreateDraft tạo bản nháp phiên bản kế tiếp (QT-TP6: tối đa một bản nháp mở).
func (s *Store) CreateDraft(ctx context.Context, code, officerID string, in DraftInput) (TemplateVersion, error) {
	var out TemplateVersion
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		h, err := s.header(ctx, tx, code, true)
		if err != nil {
			return err
		}
		if h.OpenDraftID != nil {
			return &OpenDraftError{DraftID: *h.OpenDraftID}
		}
		v, err := apply(h, TemplateVersion{Code: code}, in)
		if err != nil {
			return err
		}
		sample, _ := json.Marshal(v.SampleData)
		out, err = scanVersion(tx.QueryRow(ctx, `INSERT INTO notification.notification_template_version
			(template_code, version_no, title, body, short_body, placeholders, sample_data, change_note, drafted_by_officer_id)
			SELECT $1, coalesce(max(version_no), 0) + 1, $2, $3, $4, $5, $6::jsonb, $7, $8::uuid
			FROM notification.notification_template_version WHERE template_code = $1
			RETURNING `+versionColumns, code, v.Title, v.Body, v.ShortBody, v.Placeholders, sample, v.ChangeNote, officerID))
		return err
	})
	// Hai yêu cầu tạo bản nháp đồng thời: khoá đầu mục đã tuần tự hoá, uq_ntv_open_draft chặn lần nữa.
	if isDuplicate(err) {
		h, herr := s.header(ctx, nil, code, false)
		if herr == nil && h.OpenDraftID != nil {
			return TemplateVersion{}, &OpenDraftError{DraftID: *h.OpenDraftID}
		}
	}
	return out, wrapTemplateErr("tạo bản nháp", err)
}

func wrapTemplateErr(what string, err error) error {
	if err == nil {
		return nil
	}
	var od *OpenDraftError
	var iu *InUseError
	switch {
	case errors.Is(err, ErrNotFound), errors.Is(err, ErrNotDraft), errors.Is(err, ErrNotPublished),
		errors.Is(err, ErrSelfPublish), errors.Is(err, ErrStaleVersion), errors.As(err, &od), errors.As(err, &iu),
		template.IsDataError(err):
		return err
	}
	if _, ok := apperr.As(err); ok {
		return err
	}
	// Lỗi ràng buộc CSDL theo bảng dùng chung docs/04 mục 1.5 (libs/go/apperr/pgerr).
	if e, ok := pgerr.Translate(err); ok {
		return e
	}
	return fmt.Errorf("%s: %w", what, err)
}

// lockVersion khoá phiên bản theo điều kiện; không có trả ErrNotFound.
func lockVersion(ctx context.Context, tx pgx.Tx, where string, args ...any) (TemplateVersion, error) {
	v, err := scanVersion(tx.QueryRow(ctx, `SELECT `+versionColumns+` FROM notification.notification_template_version
		WHERE `+where+` FOR UPDATE`, args...))
	if errors.Is(err, pgx.ErrNoRows) {
		return TemplateVersion{}, ErrNotFound
	}
	return v, err
}

// UpdateDraft sửa bản nháp với khoá lạc quan theo version (If-Match). Phiên bản đã rời nháp trả
// ErrNotDraft (QT-TP4); trigger trg_ntv_content_frozen chặn thêm một lần ở CSDL.
func (s *Store) UpdateDraft(ctx context.Context, code, draftID string, ifMatch int, in DraftInput) (TemplateVersion, error) {
	var out TemplateVersion
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		h, err := s.header(ctx, tx, code, true)
		if err != nil {
			return err
		}
		cur, err := lockVersion(ctx, tx, `id = $1::uuid AND template_code = $2`, draftID, code)
		if err != nil {
			return err
		}
		if cur.Status != template.StatusDraft {
			return ErrNotDraft
		}
		if cur.Version != ifMatch {
			return ErrStaleVersion
		}
		v, err := apply(h, cur, in)
		if err != nil {
			return err
		}
		sample, _ := json.Marshal(v.SampleData)
		out, err = scanVersion(tx.QueryRow(ctx, `UPDATE notification.notification_template_version
			SET title = $2, body = $3, short_body = $4, placeholders = $5, sample_data = $6::jsonb, change_note = $7,
			    version = version + 1
			WHERE id = $1::uuid AND status = 'draft' RETURNING `+versionColumns,
			draftID, v.Title, v.Body, v.ShortBody, v.Placeholders, sample, v.ChangeNote))
		return err
	})
	return out, wrapTemplateErr("sửa bản nháp", err)
}

// Publish phát hành bản nháp (QT-TP1..TP3, TP5): người phát hành khác người soạn (so theo
// drafted_by_officer_id, kể cả khi có cả hai quyền); ghi audit.entry_recorded kèm cả hai người
// trong cùng giao dịch.
func (s *Store) Publish(ctx context.Context, code, draftID string, by outbox.Officer, effectiveFrom *time.Time, note string, at time.Time) (TemplateVersion, error) {
	var out TemplateVersion
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		h, err := s.header(ctx, tx, code, true)
		if err != nil {
			return err
		}
		cur, err := lockVersion(ctx, tx, `id = $1::uuid AND template_code = $2`, draftID, code)
		if err != nil {
			return err
		}
		if cur.Status != template.StatusDraft {
			return ErrNotDraft
		}
		if cur.DraftedBy == by.ID {
			return ErrSelfPublish
		}
		if _, err := apply(h, cur, DraftInput{}); err != nil {
			return err
		}
		eff := at
		if effectiveFrom != nil {
			eff = *effectiveFrom
		}
		out, err = scanVersion(tx.QueryRow(ctx, `UPDATE notification.notification_template_version
			SET status = 'published', published_by_officer_id = $2::uuid, published_at = $3, effective_from = $4,
			    version = version + 1
			WHERE id = $1::uuid RETURNING `+versionColumns, draftID, by.ID, at, eff))
		if err != nil {
			return err
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.notification_template
			SET status = 'published', published_version_no = $2, published_at = $3, version = version + 1
			WHERE code = $1`, code, out.VersionNo, at); err != nil {
			return fmt.Errorf("cập nhật đầu mục: %w", err)
		}
		details := map[string]any{"template_code": code, "version_no": out.VersionNo,
			"drafted_by_officer_id": out.DraftedBy, "published_by_officer_id": by.ID,
			"effective_from": eff.UTC().Format(time.RFC3339)}
		if note != "" {
			details["publish_note"] = note
		}
		return s.audit(ctx, tx, by, "template.publish", "Phát hành phiên bản mẫu thông báo", out, details, at)
	})
	return out, wrapTemplateErr("phát hành", err)
}

// Withdraw thu hồi phiên bản đã phát hành (QT-TP8: còn thông báo chờ gửi dùng phiên bản thì
// InUseError). Đầu mục trỏ sang phiên bản published số lớn nhất còn lại, hoặc withdrawn khi hết.
func (s *Store) Withdraw(ctx context.Context, code string, versionNo int, by outbox.Officer, reason string, at time.Time) (TemplateVersion, error) {
	var out TemplateVersion
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		if _, err := s.header(ctx, tx, code, true); err != nil {
			return err
		}
		cur, err := lockVersion(ctx, tx, `template_code = $1 AND version_no = $2`, code, versionNo)
		if err != nil {
			return err
		}
		if cur.Status != template.StatusPublished {
			return ErrNotPublished
		}
		var pending int
		if err := tx.QueryRow(ctx, `SELECT count(*) FROM notification.notification
			WHERE template_code = $1 AND template_version_no = $2 AND status IN ('queued', 'failed')`, code, versionNo).Scan(&pending); err != nil {
			return fmt.Errorf("đếm thông báo chờ gửi: %w", err)
		}
		if pending > 0 {
			return &InUseError{Pending: pending}
		}
		out, err = scanVersion(tx.QueryRow(ctx, `UPDATE notification.notification_template_version
			SET status = 'withdrawn', withdrawn_by_officer_id = $2::uuid, withdrawn_at = $3, withdraw_reason = $4,
			    version = version + 1
			WHERE id = $1::uuid RETURNING `+versionColumns, cur.ID, by.ID, at, reason))
		if err != nil {
			return err
		}
		if _, err := tx.Exec(ctx, `UPDATE notification.notification_template t SET
			  published_version_no = p.version_no, published_at = p.published_at,
			  status = CASE WHEN p.version_no IS NULL THEN 'withdrawn'::common.publishable_content_status ELSE 'published' END,
			  version = t.version + 1
			FROM (SELECT (SELECT version_no FROM notification.notification_template_version
			               WHERE template_code = $1 AND status = 'published' ORDER BY version_no DESC LIMIT 1) AS version_no,
			             (SELECT published_at FROM notification.notification_template_version
			               WHERE template_code = $1 AND status = 'published' ORDER BY version_no DESC LIMIT 1) AS published_at) p
			WHERE t.code = $1`, code); err != nil {
			return fmt.Errorf("cập nhật đầu mục: %w", err)
		}
		details := map[string]any{"template_code": code, "version_no": versionNo, "drafted_by_officer_id": out.DraftedBy,
			"published_by_officer_id": out.PublishedBy, "withdrawn_by_officer_id": by.ID, "withdraw_reason": reason}
		return s.audit(ctx, tx, by, "template.withdraw", "Thu hồi phiên bản mẫu thông báo", out, details, at)
	})
	return out, wrapTemplateErr("thu hồi", err)
}

// audit ghi audit.entry_recorded vào hộp thư ra. Category config_change là đề xuất của task
// T2.4b (enum audit_action_category không có giá trị riêng cho phát hành nội dung).
func (s *Store) audit(ctx context.Context, tx pgx.Tx, by outbox.Officer, action, label string, v TemplateVersion,
	details map[string]any, at time.Time) error {
	ev, err := outbox.NewOfficerAudit(ctx, by, outbox.Audit{Category: "config_change", ActionCode: action, ActionLabel: label,
		TargetType: "notification_template_version", TargetID: v.ID, TargetLabel: fmt.Sprintf("%s@v%d", v.Code, v.VersionNo),
		Details: details}, at)
	if err != nil {
		return err
	}
	return insertOutbox(ctx, tx, ev)
}

// SeedResult là kết quả nạp một mẫu khởi tạo.
type SeedResult struct {
	Code         string
	HeaderAdded  bool
	DraftID      string // rỗng khi không tạo bản nháp
	SkippedCause string
	// TopicReplaced: đầu mục đã có mang chủ đề tạm (Seed.ReplacesTopic) và đã đổi sang chủ đề đúng.
	TopicReplaced bool
}

// SeedTemplate ghi đầu mục (nếu chưa có) và bản nháp v1 (nếu mẫu chưa có phiên bản nào). Không
// phát hành, không sửa mẫu đã có phiên bản (lệnh nạp chạy lại được nhiều lần).
func (s *Store) SeedTemplate(ctx context.Context, sd template.Seed, draftedBy string) (SeedResult, error) {
	res := SeedResult{Code: sd.Code}
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		tag, err := tx.Exec(ctx, `INSERT INTO notification.notification_template (code, name, topic, channels, description)
			VALUES ($1, $2, $3, $4::text[]::common.notification_channel[], $5) ON CONFLICT (code) DO NOTHING`,
			sd.Code, sd.Name, sd.Topic, sd.Channels, sd.Description)
		if err != nil {
			return fmt.Errorf("ghi đầu mục %s: %w", sd.Code, err)
		}
		res.HeaderAdded = tag.RowsAffected() == 1
		if !res.HeaderAdded && sd.ReplacesTopic != "" {
			tag, err = tx.Exec(ctx, `UPDATE notification.notification_template SET topic = $2, version = version + 1
				WHERE code = $1 AND topic = $3`, sd.Code, sd.Topic, sd.ReplacesTopic)
			if err != nil {
				return fmt.Errorf("đổi chủ đề tạm của %s: %w", sd.Code, err)
			}
			res.TopicReplaced = tag.RowsAffected() == 1
		}
		var n int
		if err := tx.QueryRow(ctx, `SELECT count(*) FROM notification.notification_template_version WHERE template_code = $1`,
			sd.Code).Scan(&n); err != nil {
			return err
		}
		if n > 0 {
			res.SkippedCause = "mẫu đã có phiên bản"
			return nil
		}
		sample, _ := json.Marshal(sd.SampleData)
		var short *string
		if sd.ShortBody != "" {
			short = &sd.ShortBody
		}
		return tx.QueryRow(ctx, `INSERT INTO notification.notification_template_version
			(template_code, version_no, title, body, short_body, placeholders, sample_data, change_note, drafted_by_officer_id)
			VALUES ($1, 1, $2, $3, $4, $5, $6::jsonb, $7, $8::uuid) RETURNING id::text`,
			sd.Code, sd.Title, sd.Body, short, sd.Placeholders, sample, sd.ChangeNote, draftedBy).Scan(&res.DraftID)
	})
	return res, err
}
