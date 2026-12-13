package store

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"slices"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// Job là một dòng sync_job đang chạy.
type Job struct {
	ID          string
	Endpoint    string
	JobType     string // enum sync_job_type
	TriggerKind string // schedule | manual | event (chk_sync_trigger_kind)
}

// EnqueueJob tạo phiên đồng bộ ở trạng thái queued. Đã có phiên cùng loại đang chờ thì trả
// phiên đó (created = false), để lịch của nhiều bản sao service và webhook đến dồn không sinh
// phiên trùng.
func (s *Store) EnqueueJob(ctx context.Context, endpoint, jobType, trigger string) (id string, created bool, err error) {
	err = s.tx(ctx, func(t pgx.Tx) error {
		var e error
		id, created, e = enqueueJob(ctx, t, endpoint, jobType, trigger)
		return e
	})
	return id, created, err
}

func enqueueJob(ctx context.Context, t pgx.Tx, endpoint, jobType, trigger string) (id string, created bool, err error) {
	qerr := t.QueryRow(ctx, `SELECT id::text FROM land_parcel.sync_job
		WHERE endpoint_code = $1 AND job_type = $2 AND status = 'queued'
		ORDER BY created_at LIMIT 1 FOR UPDATE`, endpoint, jobType).Scan(&id)
	if qerr == nil {
		return id, false, nil
	}
	if !errors.Is(qerr, pgx.ErrNoRows) {
		return "", false, fmt.Errorf("tìm phiên đang chờ: %w", qerr)
	}
	id = events.NewID()
	if _, ierr := t.Exec(ctx, `INSERT INTO land_parcel.sync_job (id, endpoint_code, job_type, trigger_kind, status)
		VALUES ($1, $2, $3, $4, 'queued')`, id, endpoint, jobType, trigger); ierr != nil {
		return "", false, fmt.Errorf("tạo phiên đồng bộ: %w", ierr)
	}
	return id, true, nil
}

// ClaimJob nhận phiên queued cũ nhất của đầu nối khi không có phiên nào đang chạy, chuyển sang
// running và phát sync.started trong cùng giao dịch. Không có thì trả ErrNoJob. Khoá tư vấn
// theo đầu nối giữ cho nhiều bản chạy song song không cùng nhận hai phiên.
func (s *Store) ClaimJob(ctx context.Context, endpoint string, now time.Time) (Job, error) {
	var j Job
	err := s.tx(ctx, func(t pgx.Tx) error {
		if _, err := t.Exec(ctx, `SELECT pg_advisory_xact_lock(hashtext('sync_job:' || $1))`, endpoint); err != nil {
			return fmt.Errorf("khoá nhận phiên: %w", err)
		}
		var running bool
		if err := t.QueryRow(ctx, `SELECT EXISTS (SELECT 1 FROM land_parcel.sync_job
			WHERE endpoint_code = $1 AND status = 'running')`, endpoint).Scan(&running); err != nil {
			return fmt.Errorf("kiểm phiên đang chạy: %w", err)
		}
		if running {
			return ErrNoJob
		}
		err := t.QueryRow(ctx, `SELECT id::text, endpoint_code, job_type::text, trigger_kind
			FROM land_parcel.sync_job WHERE endpoint_code = $1 AND status = 'queued'
			ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED`, endpoint).
			Scan(&j.ID, &j.Endpoint, &j.JobType, &j.TriggerKind)
		if errors.Is(err, pgx.ErrNoRows) {
			return ErrNoJob
		}
		if err != nil {
			return fmt.Errorf("nhận phiên đồng bộ: %w", err)
		}
		if _, err := t.Exec(ctx, `UPDATE land_parcel.sync_job SET status = 'running', started_at = $2,
			version = version + 1 WHERE id = $1`, j.ID, now); err != nil {
			return fmt.Errorf("chuyển phiên sang running: %w", err)
		}
		ev, err := events.NewSyncStarted(ctx, j.ID, j.Endpoint, j.JobType, now)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, ev)
	})
	return j, err
}

// RecoverStale chuyển phiên running bắt đầu trước startedBefore (service dừng giữa chừng) sang
// failed và phát sync.failed cho từng phiên trong cùng giao dịch, để phiên mới nhận được.
func (s *Store) RecoverStale(ctx context.Context, endpoint string, startedBefore, now time.Time) (int, error) {
	n := 0
	err := s.tx(ctx, func(t pgx.Tx) error {
		if _, err := t.Exec(ctx, `SELECT pg_advisory_xact_lock(hashtext('sync_job:' || $1))`, endpoint); err != nil {
			return fmt.Errorf("khoá nhận phiên: %w", err)
		}
		rows, err := t.Query(ctx, `UPDATE land_parcel.sync_job SET status = 'failed', finished_at = $3,
			error_summary = $4, version = version + 1
			WHERE endpoint_code = $1 AND status = 'running' AND started_at < $2 RETURNING id::text`,
			endpoint, startedBefore, now, staleSummary)
		if err != nil {
			return fmt.Errorf("thu hồi phiên treo: %w", err)
		}
		ids, err := pgx.CollectRows(rows, pgx.RowTo[string])
		if err != nil {
			return fmt.Errorf("thu hồi phiên treo: %w", err)
		}
		for _, id := range ids {
			ev, err := events.NewSyncFailed(ctx, id, endpoint, staleSummary, now)
			if err != nil {
				return err
			}
			if err := insertOutbox(ctx, t, ev); err != nil {
				return err
			}
		}
		n = len(ids)
		return nil
	})
	return n, err
}

const staleSummary = "interrupted: phiên bị gián đoạn khi service dừng giữa chừng"

// LastCursor trả cursor_to của phiên thành công gần nhất (succeeded hoặc partial); rỗng khi
// chưa có.
func (s *Store) LastCursor(ctx context.Context, endpoint string) (string, error) {
	var c string
	err := s.pool.QueryRow(ctx, `SELECT cursor_to FROM land_parcel.sync_job
		WHERE endpoint_code = $1 AND status IN ('succeeded', 'partial') AND cursor_to IS NOT NULL
		ORDER BY finished_at DESC NULLS LAST LIMIT 1`, endpoint).Scan(&c)
	if errors.Is(err, pgx.ErrNoRows) {
		return "", nil
	}
	if err != nil {
		return "", fmt.Errorf("đọc con trỏ đồng bộ: %w", err)
	}
	return c, nil
}

// JobResult là kết quả cuối của một phiên.
type JobResult struct {
	Job            Job
	Status         string // succeeded | partial | failed
	RecordsRead    int
	RecordsMatched int
	RecordsError   int
	CursorFrom     string
	CursorTo       string
	ErrorSummary   string // không chứa dữ liệu cá nhân
	FinishedAt     time.Time
}

func nullable(s string) *string {
	if s == "" {
		return nil
	}
	return &s
}

// FinishJob ghi kết quả phiên, cập nhật đầu nối và phát sync.completed (hoặc sync.failed)
// trong cùng giao dịch. records_updated giữ 0: integration-gateway không ghi bản sao của
// land-parcel-service (docs/02 mục 3.2).
func (s *Store) FinishJob(ctx context.Context, r JobResult) error {
	return s.tx(ctx, func(t pgx.Tx) error {
		if _, err := t.Exec(ctx, `UPDATE land_parcel.sync_job SET status = $2, finished_at = $3,
			records_read = $4, records_matched = $5, records_error = $6, cursor_from = $7,
			cursor_to = $8, error_summary = $9, version = version + 1 WHERE id = $1`,
			r.Job.ID, r.Status, r.FinishedAt, r.RecordsRead, r.RecordsMatched, r.RecordsError,
			nullable(r.CursorFrom), nullable(r.CursorTo), nullable(r.ErrorSummary)); err != nil {
			return fmt.Errorf("ghi kết quả phiên: %w", err)
		}
		success := r.Status != "failed"
		if _, err := t.Exec(ctx, `UPDATE land_parcel.integration_endpoint SET last_sync_at = $2,
			last_success_at = CASE WHEN $3 THEN $2 ELSE last_success_at END,
			pending_error_count = (SELECT count(*) FROM land_parcel.sync_error_queue
			  WHERE endpoint_code = $1 AND status IN ('open', 'investigating')),
			version = version + 1 WHERE code = $1`, r.Job.Endpoint, r.FinishedAt, success); err != nil {
			return fmt.Errorf("cập nhật đầu nối: %w", err)
		}
		var ev events.Outbox
		var err error
		if success {
			ev, err = events.NewSyncCompleted(ctx, r.Job.ID, r.Status, r.RecordsRead, r.RecordsError, r.FinishedAt)
		} else {
			ev, err = events.NewSyncFailed(ctx, r.Job.ID, r.Job.Endpoint, r.ErrorSummary, r.FinishedAt)
		}
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, ev)
	})
}

// ErrorInput là một phát hiện lệch dữ liệu cần đưa vào hàng đợi.
type ErrorInput struct {
	Endpoint string
	JobID    string
	Code     string // enum sync_error_code
	Message  string
	ParcelID string // rỗng khi chưa xác định được thửa trên sàn
	// IlisParcelID là mã thửa phía iLIS (sync_error_queue.ilis_parcel_id, V005); rỗng khi không
	// biết. Ghi cả khi đã có ParcelID để khoá gộp uq_sync_error_target ổn định.
	IlisParcelID string
	// AdminUnitCode là phường xã hiện hành của thửa (theo bản sao của sàn khi có, AC-001); rỗng
	// khi chưa xác định. Ghi vào cột admin_unit_code (land_parcel V008), chính sách hàng
	// p_sync_error_scope lọc phạm vi theo cột này.
	AdminUnitCode string
	// AdminUnitCandidateCodes là các đơn vị ứng viên khi địa chỉ cũ chưa giải được
	// (e_addr_unresolved, AC-002); ghi vào cột admin_unit_candidate_codes.
	AdminUnitCandidateCodes []string
	TargetLabel             string
	PlatformValue           map[string]any
	ExternalValue           map[string]any
	At                      time.Time
}

// QueuedError là kết quả ghi hàng đợi.
type QueuedError struct {
	ID          string
	Occurrences int
	New         bool
	// Skipped: bản ghi cùng khoá đã được cán bộ xử lý (resolved, ignored); không mở lại, không
	// ghi đè phán quyết.
	Skipped bool
}

// QueueError ghi hoặc gom một lỗi data_conflict vào sync_error_queue theo uq_sync_error_target
// (V009: sáu biểu thức, thêm COALESCE(reconcile_request_id, uuid 0) sau COALESCE(ilis_parcel_id, ”)
// của V005). Bộ đồng bộ không đặt reconcile_request_id nên lỗi của nó gom theo uuid 0 như trước.
// Bản ghi mới phát sync.error_queued và audit.entry_recorded trong cùng giao dịch. Giao dịch
// mang biến phiên system (p_sync_error_system, land_parcel V008).
func (s *Store) QueueError(ctx context.Context, in ErrorInput) (QueuedError, error) {
	var q QueuedError
	pv, err := json.Marshal(in.PlatformValue)
	if err != nil {
		return q, fmt.Errorf("platform_value: %w", err)
	}
	ev, err := json.Marshal(in.ExternalValue)
	if err != nil {
		return q, fmt.Errorf("external_value: %w", err)
	}
	err = s.tx(ctx, func(t pgx.Tx) error {
		newID := events.NewID()
		row := t.QueryRow(ctx, `INSERT INTO land_parcel.sync_error_queue
			(id, endpoint_code, sync_job_id, error_code, error_message, parcel_id, platform_value,
			 external_value, first_seen_at, last_seen_at, ilis_parcel_id, admin_unit_code,
			 admin_unit_candidate_codes)
			VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $9, $10, $11, $12)
			ON CONFLICT (endpoint_code, error_code,
			  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
			  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
			  COALESCE(ilis_parcel_id, ''),
			  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid))
			DO UPDATE SET occurrence_count = sync_error_queue.occurrence_count + 1,
			  last_seen_at = EXCLUDED.last_seen_at, sync_job_id = EXCLUDED.sync_job_id,
			  error_message = EXCLUDED.error_message, platform_value = EXCLUDED.platform_value,
			  external_value = EXCLUDED.external_value, admin_unit_code = EXCLUDED.admin_unit_code,
			  admin_unit_candidate_codes = EXCLUDED.admin_unit_candidate_codes,
			  version = sync_error_queue.version + 1
			WHERE sync_error_queue.status IN ('open', 'investigating')
			RETURNING id::text, occurrence_count, (xmax = 0)`,
			newID, in.Endpoint, nullable(in.JobID), in.Code, in.Message, nullable(in.ParcelID), pv, ev, in.At,
			nullable(strings.TrimSpace(in.IlisParcelID)), nullable(strings.TrimSpace(in.AdminUnitCode)),
			candidateCodes(in.AdminUnitCandidateCodes))
		err := row.Scan(&q.ID, &q.Occurrences, &q.New)
		if errors.Is(err, pgx.ErrNoRows) {
			q.Skipped = true
			return nil
		}
		if err != nil {
			return fmt.Errorf("ghi hàng đợi lỗi đồng bộ: %w", err)
		}
		if !q.New {
			return nil
		}
		queued, err := events.NewSyncErrorQueued(ctx, q.ID, in.Code, in.ParcelID, q.Occurrences, in.At)
		if err != nil {
			return err
		}
		audit, err := events.NewAuditEntry(ctx, events.Audit{
			ActionCode:    "sync_error.queue",
			ActionLabel:   "Phát hiện lệch dữ liệu với iLIS, đưa vào hàng đợi lỗi đồng bộ",
			TargetType:    "sync_error_queue",
			TargetID:      q.ID,
			TargetLabel:   in.TargetLabel,
			Result:        "needs_review",
			AdminUnitCode: in.AdminUnitCode,
			Details:       map[string]any{"error_code": in.Code, "sync_job_id": in.JobID, "parcel_id": nullable(in.ParcelID)},
		}, in.At)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, queued, audit)
	})
	return q, err
}

// candidateCodes trả danh sách mã ứng viên đã bỏ trống, không trùng, không nil (cột NOT NULL).
func candidateCodes(in []string) []string {
	out := make([]string, 0, len(in))
	for _, c := range in {
		c = strings.TrimSpace(c)
		if c != "" && !slices.Contains(out, c) {
			out = append(out, c)
		}
	}
	return out
}
