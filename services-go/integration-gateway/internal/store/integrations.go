package store

// Truy vấn của /api/v1/admin/integrations* (task T3.1). Mọi truy vấn chạy trong officerTx (đặt biến phiên của cán
// bộ). Nhật ký gọi kết nối KHÔNG có nội dung thông điệp (QT-IL1): chỉ đọc cột siêu dữ liệu, message_body_recorded
// suy từ payload_capture.

import (
	"context"
	"errors"
	"fmt"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// Endpoint là một dòng integration_endpoint theo IntegrationEndpoint (OpenAPI).
type Endpoint struct {
	Code              string
	Name              string
	OwnerAgency       string
	Purpose           string
	Status            string
	SyncMode          string
	SyncScheduleCron  *string
	AvgLatencyMs      *int
	LatencyWarningMs  int
	LastSyncAt        *time.Time
	PendingErrorCount int
	CircuitState      string
	RiskNote          *string
	IsActive          bool
	Version           int
	// Calls24h, P95LatencyMs24h, Rejected24h tính từ integration_call_log 24 giờ qua (QT-IL8, T3.C1): rejected là
	// error_class auth hoặc rate_limit; P95 null khi không có lần gọi.
	Calls24h        int
	P95LatencyMs24h *int
	Rejected24h     int
	// SuccessRate24h là phần trăm hai chữ số thập phân số lần gọi có error_class rỗng trên Calls24h; nil khi
	// Calls24h = 0 (docs/04 QT-IL10, task T3.C2). Cùng cách tính với EndpointMeta.SuccessRate24h.
	SuccessRate24h *float64
}

// EndpointMeta là IntegrationMeta (OpenAPI).
type EndpointMeta struct {
	ActiveConnectors int
	TotalConnectors  int
	PendingErrors    int
	Calls24h         int
	SuccessRate24h   *float64
	AvgLatencyMs     *int
}

const endpointCols = `code, name, owner_agency, purpose, status::text, sync_mode, sync_schedule_cron, avg_latency_ms,
  latency_warning_ms, last_sync_at, pending_error_count, circuit_state, risk_note, is_active, version`

func scanEndpoint(row pgx.Row) (Endpoint, error) {
	var e Endpoint
	err := row.Scan(&e.Code, &e.Name, &e.OwnerAgency, &e.Purpose, &e.Status, &e.SyncMode, &e.SyncScheduleCron,
		&e.AvgLatencyMs, &e.LatencyWarningMs, &e.LastSyncAt, &e.PendingErrorCount, &e.CircuitState, &e.RiskNote,
		&e.IsActive, &e.Version)
	return e, err
}

// ListEndpoints trả tám đầu nối và số liệu tổng hợp. calls_24h, success_rate_24h tính từ integration_call_log (cột
// call_count_24h, success_rate_24h của bảng không được duy trì). active_connectors đếm đầu nối is_active có trạng
// thái khác not_connected (đề xuất, CẦN CHỐT: T3.1-INTEGRATION-META).
func (s *Store) ListEndpoints(ctx context.Context, sc Scope, now time.Time) ([]Endpoint, EndpointMeta, error) {
	var out []Endpoint
	var m EndpointMeta
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		rows, err := t.Query(ctx, `SELECT `+endpointCols+` FROM land_parcel.integration_endpoint ORDER BY code`)
		if err != nil {
			return fmt.Errorf("đọc integration_endpoint: %w", err)
		}
		defer rows.Close()
		var latSum, latN int
		for rows.Next() {
			e, err := scanEndpoint(rows)
			if err != nil {
				return fmt.Errorf("đọc dòng integration_endpoint: %w", err)
			}
			out = append(out, e)
			m.TotalConnectors++
			m.PendingErrors += e.PendingErrorCount
			if e.IsActive && e.Status != "not_connected" {
				m.ActiveConnectors++
			}
			if e.AvgLatencyMs != nil {
				latSum += *e.AvgLatencyMs
				latN++
			}
		}
		if err := rows.Err(); err != nil {
			return fmt.Errorf("duyệt integration_endpoint: %w", err)
		}
		if latN > 0 {
			v := latSum / latN
			m.AvgLatencyMs = &v
		}
		if err := endpointStats(ctx, t, out, now.Add(-24*time.Hour)); err != nil {
			return err
		}
		var ok int
		if err := t.QueryRow(ctx, `SELECT count(*), count(*) FILTER (WHERE error_class IS NULL)
			FROM land_parcel.integration_call_log WHERE occurred_at >= $1`, now.Add(-24*time.Hour)).Scan(&m.Calls24h, &ok); err != nil {
			return fmt.Errorf("đếm nhật ký gọi 24 giờ: %w", err)
		}
		m.SuccessRate24h = successRate(ok, m.Calls24h)
		return nil
	})
	return out, m, err
}

// GetEndpoint đọc một đầu nối; không có thì NOT_FOUND.
func (s *Store) GetEndpoint(ctx context.Context, sc Scope, code string) (Endpoint, error) {
	var e Endpoint
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		var err error
		e, err = scanEndpoint(t.QueryRow(ctx, `SELECT `+endpointCols+` FROM land_parcel.integration_endpoint WHERE code = $1`, code))
		if errors.Is(err, pgx.ErrNoRows) {
			return apperr.New(apperr.NotFound)
		}
		if err != nil {
			return err
		}
		one := []Endpoint{e}
		if err := endpointStats(ctx, t, one, time.Now().Add(-24*time.Hour)); err != nil {
			return err
		}
		e = one[0]
		return nil
	})
	return e, err
}

// EndpointPatch là phần sửa được qua PATCH: lịch đồng bộ, ngưỡng cảnh báo độ trễ.
type EndpointPatch struct {
	SetCron          bool
	SyncScheduleCron *string
	LatencyWarningMs *int
}

// PatchEndpoint sửa đầu nối theo version (If-Match) và ghi kiểm toán trong cùng giao dịch.
func (s *Store) PatchEndpoint(ctx context.Context, sc Scope, code string, version int, p EndpointPatch,
	audit func(before, after Endpoint) ([]events.Outbox, error)) (Endpoint, error) {
	var after Endpoint
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		before, err := scanEndpoint(t.QueryRow(ctx, `SELECT `+endpointCols+` FROM land_parcel.integration_endpoint
			WHERE code = $1 FOR UPDATE`, code))
		if errors.Is(err, pgx.ErrNoRows) {
			return apperr.New(apperr.NotFound)
		}
		if err != nil {
			return fmt.Errorf("đọc đầu nối: %w", err)
		}
		if before.Version != version {
			return apperr.New(apperr.ConflictStaleVersion)
		}
		after, err = scanEndpoint(t.QueryRow(ctx, `UPDATE land_parcel.integration_endpoint SET
			sync_schedule_cron = CASE WHEN $2 THEN $3 ELSE sync_schedule_cron END,
			latency_warning_ms = COALESCE($4, latency_warning_ms), version = version + 1
			WHERE code = $1 RETURNING `+endpointCols, code, p.SetCron, p.SyncScheduleCron, p.LatencyWarningMs))
		if err != nil {
			return fmt.Errorf("sửa đầu nối: %w", err)
		}
		evs, err := audit(before, after)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, evs...)
	})
	return after, err
}

// endpointStats điền số liệu 24 giờ của từng đầu nối trong một câu truy vấn.
// successRate là phần trăm làm tròn xuống hai chữ số thập phân; nil khi không có lần gọi (QT-IL10).
func successRate(ok, calls int) *float64 {
	if calls <= 0 {
		return nil
	}
	v := float64(ok*10000/calls) / 100
	return &v
}

func endpointStats(ctx context.Context, t pgx.Tx, eps []Endpoint, since time.Time) error {
	rows, err := t.Query(ctx, `SELECT endpoint_code, count(*)::int,
		  (percentile_disc(0.95) WITHIN GROUP (ORDER BY latency_ms))::int,
		  (count(*) FILTER (WHERE error_class IN ('auth', 'rate_limit')))::int,
		  (count(*) FILTER (WHERE error_class IS NULL))::int
		FROM land_parcel.integration_call_log WHERE occurred_at >= $1 GROUP BY endpoint_code`, since)
	if err != nil {
		return fmt.Errorf("số liệu gọi 24 giờ theo đầu nối: %w", err)
	}
	defer rows.Close()
	type stat struct {
		calls, rejected, ok int
		p95                 *int
	}
	byCode := map[string]stat{}
	for rows.Next() {
		var code string
		var st stat
		if err := rows.Scan(&code, &st.calls, &st.p95, &st.rejected, &st.ok); err != nil {
			return fmt.Errorf("đọc số liệu gọi 24 giờ: %w", err)
		}
		byCode[code] = st
	}
	if err := rows.Err(); err != nil {
		return err
	}
	for i := range eps {
		st := byCode[eps[i].Code]
		eps[i].Calls24h, eps[i].P95LatencyMs24h, eps[i].Rejected24h = st.calls, st.p95, st.rejected
		eps[i].SuccessRate24h = successRate(st.ok, st.calls)
	}
	return nil
}

// Call là một dòng integration_call_log theo IntegrationApiCall (OpenAPI).
type Call struct {
	ID                  string
	EndpointCode        string
	Operation           string
	Direction           string
	OccurredAt          time.Time
	HTTPStatus          *int
	ResultCode          string
	LatencyMs           int
	RetryCount          int
	TraceID             string
	CorrelatedSyncJobID *string
	MessageBodyRecorded bool
	// CaseCode là mã hồ sơ của lần gọi nếu có (land_parcel V013).
	CaseCode *string
}

// CallFilter là bộ lọc nhật ký gọi.
type CallFilter struct {
	EndpointCode string
	ResultCode   string
	From, To     *time.Time
	MinLatencyMs *int
	CaseCode     string
}

// CallCursor là vị trí keyset (occurred_at, id) giảm dần.
type CallCursor struct {
	OccurredAt time.Time
	ID         string
}

const callCols = `id::text, endpoint_code, operation, direction::text, occurred_at, http_status, result_code, latency_ms,
  retry_count, trace_id, correlated_sync_job_id::text, payload_capture = 'verbose_window', case_code`

func scanCall(row pgx.Row) (Call, error) {
	var c Call
	err := row.Scan(&c.ID, &c.EndpointCode, &c.Operation, &c.Direction, &c.OccurredAt, &c.HTTPStatus, &c.ResultCode,
		&c.LatencyMs, &c.RetryCount, &c.TraceID, &c.CorrelatedSyncJobID, &c.MessageBodyRecorded, &c.CaseCode)
	return c, err
}

func (f CallFilter) where(args []any) (string, []any) {
	var conds []string
	add := func(cond string, v any) {
		args = append(args, v)
		conds = append(conds, fmt.Sprintf(cond, len(args)))
	}
	if f.EndpointCode != "" {
		add("endpoint_code = $%d", f.EndpointCode)
	}
	if f.ResultCode != "" {
		add("result_code = $%d", f.ResultCode)
	}
	if f.From != nil {
		add("occurred_at >= $%d", *f.From)
	}
	if f.To != nil {
		add("occurred_at < $%d", *f.To)
	}
	if f.MinLatencyMs != nil {
		add("latency_ms >= $%d", *f.MinLatencyMs)
	}
	if f.CaseCode != "" {
		add("case_code = $%d", f.CaseCode)
	}
	if len(conds) == 0 {
		return "true", args
	}
	return strings.Join(conds, " AND "), args
}

// ListCalls đọc nhật ký gọi theo keyset; trả thêm một dòng để biết có trang sau.
// CẦN CHỐT: T3.1-CALL-LOG-SCOPE — QT-IL6 đòi lọc theo phạm vi nhưng integration_call_log không có cột đơn vị hành
// chính; hiện mọi cán bộ có integration.log.read thấy toàn bộ (cùng cách GET /admin/sync-jobs).
func (s *Store) ListCalls(ctx context.Context, sc Scope, f CallFilter, after *CallCursor, limit int) ([]Call, bool, error) {
	var out []Call
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		cond, args := f.where(nil)
		if after != nil {
			args = append(args, after.OccurredAt, after.ID)
			cond += fmt.Sprintf(" AND (occurred_at, id) < ($%d, $%d::uuid)", len(args)-1, len(args))
		}
		args = append(args, limit+1)
		rows, err := t.Query(ctx, `SELECT `+callCols+` FROM land_parcel.integration_call_log WHERE `+cond+
			fmt.Sprintf(` ORDER BY occurred_at DESC, id DESC LIMIT $%d`, len(args)), args...)
		if err != nil {
			return fmt.Errorf("đọc nhật ký gọi: %w", err)
		}
		defer rows.Close()
		for rows.Next() {
			c, err := scanCall(rows)
			if err != nil {
				return fmt.Errorf("đọc dòng nhật ký gọi: %w", err)
			}
			out = append(out, c)
		}
		return rows.Err()
	})
	if err != nil {
		return nil, false, err
	}
	more := len(out) > limit
	if more {
		out = out[:limit]
	}
	return out, more, nil
}

// GetCall đọc một lần gọi; không có thì NOT_FOUND.
func (s *Store) GetCall(ctx context.Context, sc Scope, id string) (Call, error) {
	var c Call
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		var err error
		c, err = scanCall(t.QueryRow(ctx, `SELECT `+callCols+` FROM land_parcel.integration_call_log WHERE id = $1::uuid`, id))
		if errors.Is(err, pgx.ErrNoRows) {
			return apperr.New(apperr.NotFound)
		}
		return err
	})
	return c, err
}

// ExportCalls đếm bản ghi khớp bộ lọc; nếu không vượt maxRecords thì đọc toàn bộ (không có nội dung thông điệp,
// QT-IL4) và ghi kiểm toán trong cùng giao dịch. Vượt thì trả số đếm và EXPORT_APPROVAL_REQUIRED.
func (s *Store) ExportCalls(ctx context.Context, sc Scope, f CallFilter, maxRecords int,
	audit func(count int) ([]events.Outbox, error)) ([]Call, int, error) {
	var out []Call
	var total int
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		cond, args := f.where(nil)
		if err := t.QueryRow(ctx, `SELECT count(*) FROM land_parcel.integration_call_log WHERE `+cond, args...).Scan(&total); err != nil {
			return fmt.Errorf("đếm nhật ký gọi: %w", err)
		}
		if total > maxRecords {
			return apperr.New(apperr.ExportApprovalRequired)
		}
		rows, err := t.Query(ctx, `SELECT `+callCols+` FROM land_parcel.integration_call_log WHERE `+cond+
			` ORDER BY occurred_at DESC, id DESC`, args...)
		if err != nil {
			return fmt.Errorf("đọc nhật ký gọi: %w", err)
		}
		for rows.Next() {
			c, err := scanCall(rows)
			if err != nil {
				rows.Close()
				return fmt.Errorf("đọc dòng nhật ký gọi: %w", err)
			}
			out = append(out, c)
		}
		rows.Close()
		if err := rows.Err(); err != nil {
			return err
		}
		evs, err := audit(len(out))
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, evs...)
	})
	return out, total, err
}

// VerboseWindow là một dòng integration_verbose_window.
type VerboseWindow struct {
	ID                   string
	EndpointCode         string
	EnabledByOfficerID   string
	ApprovedByOfficerID  string
	Reason               string
	DurationMinutes      int
	StartedAt            time.Time
	ExpiresAt            time.Time
	DisabledAt           *time.Time
	DisabledByOfficerID  *string
	PayloadRetentionDays int
}

const windowCols = `id::text, endpoint_code, enabled_by_officer_id::text, approved_by_officer_id::text, reason,
  duration_minutes, started_at, expires_at, disabled_at, disabled_by_officer_id::text, payload_retention_days`

func scanWindow(row pgx.Row) (VerboseWindow, error) {
	var v VerboseWindow
	err := row.Scan(&v.ID, &v.EndpointCode, &v.EnabledByOfficerID, &v.ApprovedByOfficerID, &v.Reason, &v.DurationMinutes,
		&v.StartedAt, &v.ExpiresAt, &v.DisabledAt, &v.DisabledByOfficerID, &v.PayloadRetentionDays)
	return v, err
}

// closeExpired đóng các cửa sổ đã hết hạn còn mở để chỉ mục duy nhất uq_ivw_open không chặn lần bật mới (QT-IL2: tự
// tắt khi hết hạn; disabled_by_officer_id rỗng nghĩa là hệ thống tự tắt). code rỗng: mọi đầu nối. Mỗi cửa sổ đóng ghi
// audit_log config_change và cảnh báo integration_verbose_logging_disabled cùng giao dịch (QT-IL3, QT-IL9; docs/09
// mục 9.5: "tắt bằng tay hoặc hết hạn"). Trả số cửa sổ đã đóng.
func closeExpired(ctx context.Context, t pgx.Tx, code string, now time.Time) (int, error) {
	rows, err := t.Query(ctx, `UPDATE land_parcel.integration_verbose_window SET disabled_at = expires_at, version = version + 1
		WHERE ($1 = '' OR endpoint_code = $1) AND disabled_at IS NULL AND expires_at <= $2 RETURNING `+windowCols, code, now)
	if err != nil {
		return 0, fmt.Errorf("đóng cửa sổ ghi tạm đã hết hạn: %w", err)
	}
	closed, err := pgx.CollectRows(rows, func(r pgx.CollectableRow) (VerboseWindow, error) { return scanWindow(r) })
	if err != nil {
		return 0, fmt.Errorf("đọc cửa sổ ghi tạm vừa đóng: %w", err)
	}
	for _, v := range closed {
		evs, err := expiredWindowEvents(ctx, v, now)
		if err != nil {
			return 0, err
		}
		if err := insertOutbox(ctx, t, evs...); err != nil {
			return 0, err
		}
	}
	return len(closed), nil
}

// expiredWindowEvents dựng bản ghi kiểm toán (tác nhân system) và cảnh báo tắt ghi tạm khi cửa sổ hết hạn. Không mang
// lý do bật (văn bản tự do) để không lộ dữ liệu cá nhân.
func expiredWindowEvents(ctx context.Context, v VerboseWindow, now time.Time) ([]events.Outbox, error) {
	details := map[string]any{"endpoint_code": v.EndpointCode, "window_id": v.ID, "duration_minutes": v.DurationMinutes,
		"approved_by_officer_id": v.ApprovedByOfficerID, "expires_at": v.ExpiresAt.UTC().Format(time.RFC3339),
		"disabled_reason": "expired"}
	ev, err := events.NewSystemAuditEntry(ctx, "config_change", events.Audit{ActionCode: "integration.verbose_logging.disable",
		ActionLabel: "Tự tắt ghi tạm nội dung thông điệp khi hết hạn", TargetType: "integration_verbose_window",
		TargetID: v.ID, TargetLabel: v.EndpointCode, Result: "success", IsSensitive: true, Details: details}, now)
	if err != nil {
		return nil, fmt.Errorf("dựng kiểm toán tắt ghi tạm: %w", err)
	}
	alert, err := events.NewSecurityAlertRaised(ctx, events.SecurityAlert{AlertCode: events.AlertVerboseLoggingDisabled,
		RelatedAuditLogID: ev.AggregateID, Details: details}, now)
	if err != nil {
		return nil, fmt.Errorf("dựng cảnh báo tắt ghi tạm: %w", err)
	}
	return []events.Outbox{ev, alert}, nil
}

// ExpireVerboseWindows đóng mọi cửa sổ ghi tạm đã hết hạn (chạy định kỳ, tác nhân system) và phát kiểm toán, cảnh
// báo cho từng cửa sổ. Trả số cửa sổ đã đóng.
func (s *Store) ExpireVerboseWindows(ctx context.Context, now time.Time) (int, error) {
	var n int
	err := s.tx(ctx, func(t pgx.Tx) error {
		var err error
		n, err = closeExpired(ctx, t, "", now)
		return err
	})
	return n, err
}

func endpointExists(ctx context.Context, t pgx.Tx, code string) error {
	var ok bool
	if err := t.QueryRow(ctx, `SELECT EXISTS (SELECT 1 FROM land_parcel.integration_endpoint WHERE code = $1)`, code).Scan(&ok); err != nil {
		return fmt.Errorf("kiểm đầu nối: %w", err)
	}
	if !ok {
		return apperr.New(apperr.NotFound)
	}
	return nil
}

// OpenVerboseWindow mở cửa sổ ghi tạm có thời hạn (QT-IL2, QT-IL3). Đang có cửa sổ mở thì CONFLICT_DUPLICATE.
func (s *Store) OpenVerboseWindow(ctx context.Context, sc Scope, in VerboseWindow, now time.Time,
	audit func(VerboseWindow) ([]events.Outbox, error)) (VerboseWindow, error) {
	var w VerboseWindow
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		if err := endpointExists(ctx, t, in.EndpointCode); err != nil {
			return err
		}
		if _, err := closeExpired(ctx, t, in.EndpointCode, now); err != nil {
			return err
		}
		var err error
		w, err = scanWindow(t.QueryRow(ctx, `INSERT INTO land_parcel.integration_verbose_window
			(id, endpoint_code, enabled_by_officer_id, approved_by_officer_id, reason, duration_minutes, started_at, expires_at)
			VALUES ($1, $2, $3::uuid, $4::uuid, $5, $6, $7, $8)
			ON CONFLICT (endpoint_code) WHERE disabled_at IS NULL DO NOTHING RETURNING `+windowCols,
			events.NewID(), in.EndpointCode, in.EnabledByOfficerID, in.ApprovedByOfficerID, in.Reason, in.DurationMinutes,
			now, now.Add(time.Duration(in.DurationMinutes)*time.Minute)))
		if errors.Is(err, pgx.ErrNoRows) {
			return apperr.New(apperr.ConflictDuplicate)
		}
		if err != nil {
			return fmt.Errorf("mở cửa sổ ghi tạm: %w", err)
		}
		evs, err := audit(w)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, evs...)
	})
	return w, err
}

// CloseVerboseWindow tắt trước thời hạn cửa sổ đang mở; không có thì NOT_FOUND.
func (s *Store) CloseVerboseWindow(ctx context.Context, sc Scope, code, by string, now time.Time,
	audit func(VerboseWindow) ([]events.Outbox, error)) (VerboseWindow, error) {
	var w VerboseWindow
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		if err := endpointExists(ctx, t, code); err != nil {
			return err
		}
		if _, err := closeExpired(ctx, t, code, now); err != nil {
			return err
		}
		var err error
		w, err = scanWindow(t.QueryRow(ctx, `UPDATE land_parcel.integration_verbose_window SET disabled_at = $2,
			disabled_by_officer_id = $3::uuid, version = version + 1
			WHERE endpoint_code = $1 AND disabled_at IS NULL RETURNING `+windowCols, code, now, by))
		if errors.Is(err, pgx.ErrNoRows) {
			return apperr.New(apperr.NotFound)
		}
		if err != nil {
			return fmt.Errorf("tắt cửa sổ ghi tạm: %w", err)
		}
		evs, err := audit(w)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, evs...)
	})
	return w, err
}
