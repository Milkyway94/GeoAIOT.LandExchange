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
	// Skipped: lệch tái phát rơi vào ngoại lệ của docs/03 mục 10.5 "Lệch tái phát" (quyết định đóng
	// gần nhất là confirm_platform hoặc ignored, giá trị hai bên không đổi). Chỉ tăng
	// occurrence_count, version và cập nhật last_seen_at, updated_at của dòng đã đóng (ID); không mở dòng mới, không sửa phán
	// quyết, không phát sự kiện.
	Skipped bool
}

// uuidZero là giá trị COALESCE của các cột uuid trong uq_sync_error_target.
const uuidZero = "'00000000-0000-0000-0000-000000000000'::uuid"

// targetWhere so năm biểu thức đầu của uq_sync_error_target (V011, V013) với $1 endpoint, $2 mã lỗi,
// $3 parcel_id, $4 ilis_parcel_id; bộ đồng bộ không đặt payment_transaction_id và
// reconcile_request_id. Điều kiện reconcile_request_id IS NULL giữ dòng yêu cầu đối chiếu của
// công dân (không đi theo quy tắc lệch tái phát, docs/04 QT-P5) ngoài mọi câu tra của bộ đồng bộ;
// treasury_reconciliation_id IS NULL giữ dòng e_treasury_ref (land_parcel V013) ngoài như vậy.
const targetWhere = `endpoint_code = $1 AND error_code = $2
	AND COALESCE(parcel_id, ` + uuidZero + `) = COALESCE($3::uuid, ` + uuidZero + `)
	AND COALESCE(payment_transaction_id, ` + uuidZero + `) = ` + uuidZero + `
	AND COALESCE(ilis_parcel_id, '') = COALESCE($4::text, '')
	AND reconcile_request_id IS NULL
	AND treasury_reconciliation_id IS NULL`

// queueRow là tham số đã chuẩn hoá của một lần ghi hàng đợi.
type queueRow struct {
	in       ErrorInput
	parcelID *string
	ilisID   *string
	unit     *string
	pv, ev   []byte
}

// QueueError ghi một phát hiện lệch của bộ đồng bộ vào sync_error_queue theo quy tắc "Lệch tái
// phát" (docs/03 mục 10.5, docs/04 QT-I10, land_parcel V011):
//  1. Có dòng mở (open, investigating) cùng đối tượng: gom vào dòng đó, không phát lại sự kiện.
//  2. Không có dòng mở, dòng đóng gần nhất có resolution_action = confirm_platform hoặc status =
//     ignored, và platform_value, external_value bằng đúng (jsonb): chỉ tăng occurrence_count,
//     last_seen_at của dòng đóng (Skipped).
//  3. Còn lại: mở dòng open mới, phát sync.error_queued và audit.entry_recorded trong cùng giao
//     dịch; land-parcel-service khoá lại thửa theo sự kiện đó.
//
// Không nhánh nào tự hoà giải: không ghi về iLIS, không sửa bản sao thửa. Khoá tư vấn theo đối
// tượng tuần tự hoá các lượt đồng bộ chạy cùng lúc; ON CONFLICT trên chỉ mục một phần
// uq_sync_error_target là lưới an toàn cuối: mỗi đối tượng nhiều nhất một dòng mở. Giao dịch
// mang biến phiên system (p_sync_error_system, land_parcel V008).
func (s *Store) QueueError(ctx context.Context, in ErrorInput) (QueuedError, error) {
	var q QueuedError
	r := queueRow{in: in, parcelID: nullable(in.ParcelID), ilisID: nullable(strings.TrimSpace(in.IlisParcelID)),
		unit: nullable(strings.TrimSpace(in.AdminUnitCode))}
	var err error
	if r.pv, err = json.Marshal(in.PlatformValue); err != nil {
		return q, fmt.Errorf("platform_value: %w", err)
	}
	if r.ev, err = json.Marshal(in.ExternalValue); err != nil {
		return q, fmt.Errorf("external_value: %w", err)
	}
	err = s.tx(ctx, func(t pgx.Tx) error {
		if _, err := t.Exec(ctx, `SELECT pg_advisory_xact_lock(hashtextextended($1, 0))`, targetLockKey(r)); err != nil {
			return fmt.Errorf("khoá đối tượng lỗi đồng bộ: %w", err)
		}
		merged, err := mergeOpen(ctx, t, r, &q)
		if err != nil || merged {
			return err
		}
		kept, err := keepClosedDecision(ctx, t, r, &q)
		if err != nil || kept {
			return err
		}
		return insertOpen(ctx, t, r, &q)
	})
	return q, err
}

// targetLockKey là khoá tư vấn của đối tượng (năm biểu thức đầu của uq_sync_error_target).
func targetLockKey(r queueRow) string {
	deref := func(p *string) string {
		if p == nil {
			return ""
		}
		return *p
	}
	return strings.Join([]string{"sync_error", r.in.Endpoint, r.in.Code, deref(r.parcelID), deref(r.ilisID)}, "|")
}

// mergeOpen gom vào dòng mở cùng đối tượng (bước 1).
func mergeOpen(ctx context.Context, t pgx.Tx, r queueRow, q *QueuedError) (bool, error) {
	err := t.QueryRow(ctx, `UPDATE land_parcel.sync_error_queue SET occurrence_count = occurrence_count + 1,
		  last_seen_at = $5, sync_job_id = $6, error_message = $7, platform_value = $8, external_value = $9,
		  admin_unit_code = $10, admin_unit_candidate_codes = $11, version = version + 1
		WHERE `+targetWhere+` AND status IN ('open', 'investigating')
		RETURNING id::text, occurrence_count`,
		r.in.Endpoint, r.in.Code, r.parcelID, r.ilisID, r.in.At, nullable(r.in.JobID), r.in.Message, r.pv, r.ev,
		r.unit, candidateCodes(r.in.AdminUnitCandidateCodes)).Scan(&q.ID, &q.Occurrences)
	if errors.Is(err, pgx.ErrNoRows) {
		return false, nil
	}
	if err != nil {
		return false, fmt.Errorf("gom vào bản ghi lỗi đồng bộ đang mở: %w", err)
	}
	return true, nil
}

// keepClosedDecision xét ngoại lệ lệch tái phát (bước 2) trên dòng đóng gần nhất của cùng đối
// tượng (idx_sync_error_target_closed), chỉ trong dòng reconcile_request_id IS NULL (targetWhere,
// T2.C8). Chỉ sửa occurrence_count, last_seen_at, updated_at và version + 1 (khoá lạc quan của
// POST /admin/sync-errors/{id}/resolve thấy dòng đã đổi, T2.C8); không đụng status, resolution_*, resolved_*, platform_value, external_value,
// locked_parcel; không phát sự kiện.
// CẦN CHỐT: CC-186 — ngoại lệ này là đề xuất của tài liệu (docs/03 mục 10.5, docs/04 QT-I10);
// chủ đầu tư có thể yêu cầu mọi lần lệch tái phát đều mở dòng mới, hoặc đặt thời hạn hiệu lực
// cho quyết định ignored.
func keepClosedDecision(ctx context.Context, t pgx.Tx, r queueRow, q *QueuedError) (bool, error) {
	var (
		id      string
		decided bool // quyết định gần nhất là confirm_platform hoặc ignored
		same    bool // platform_value, external_value bằng đúng (jsonb)
	)
	err := t.QueryRow(ctx, `SELECT id::text,
		  COALESCE(resolution_action = 'confirm_platform', false) OR status = 'ignored',
		  platform_value IS NOT DISTINCT FROM $5::jsonb AND external_value IS NOT DISTINCT FROM $6::jsonb
		FROM land_parcel.sync_error_queue
		WHERE `+targetWhere+` AND status IN ('resolved', 'ignored')
		ORDER BY resolved_at DESC NULLS LAST, created_at DESC, id DESC LIMIT 1 FOR UPDATE`,
		r.in.Endpoint, r.in.Code, r.parcelID, r.ilisID, r.pv, r.ev).Scan(&id, &decided, &same)
	if errors.Is(err, pgx.ErrNoRows) {
		return false, nil
	}
	if err != nil {
		return false, fmt.Errorf("tra quyết định đóng gần nhất: %w", err)
	}
	if !decided || !same {
		return false, nil
	}
	err = t.QueryRow(ctx, `UPDATE land_parcel.sync_error_queue SET occurrence_count = occurrence_count + 1,
		  last_seen_at = GREATEST(last_seen_at, $2), updated_at = now(), version = version + 1
		WHERE id = $1::uuid RETURNING id::text, occurrence_count`, id, r.in.At).Scan(&q.ID, &q.Occurrences)
	if err != nil {
		return false, fmt.Errorf("ghi nhận lệch tái phát trên bản ghi đã đóng: %w", err)
	}
	q.Skipped = true
	return true, nil
}

// insertOpen mở dòng open mới và phát sự kiện (bước 3).
func insertOpen(ctx context.Context, t pgx.Tx, r queueRow, q *QueuedError) error {
	in := r.in
	err := t.QueryRow(ctx, `INSERT INTO land_parcel.sync_error_queue
			(id, endpoint_code, sync_job_id, error_code, error_message, parcel_id, platform_value,
			 external_value, first_seen_at, last_seen_at, ilis_parcel_id, admin_unit_code,
			 admin_unit_candidate_codes)
			VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $9, $10, $11, $12)
			ON CONFLICT (endpoint_code, error_code,
			  COALESCE(parcel_id, `+uuidZero+`),
			  COALESCE(payment_transaction_id, `+uuidZero+`),
			  COALESCE(ilis_parcel_id, ''),
			  COALESCE(reconcile_request_id, `+uuidZero+`),
			  COALESCE(treasury_reconciliation_id, `+uuidZero+`))
			  WHERE status IN ('open', 'investigating')
			DO UPDATE SET occurrence_count = sync_error_queue.occurrence_count + 1,
			  last_seen_at = EXCLUDED.last_seen_at, sync_job_id = EXCLUDED.sync_job_id,
			  error_message = EXCLUDED.error_message, platform_value = EXCLUDED.platform_value,
			  external_value = EXCLUDED.external_value, admin_unit_code = EXCLUDED.admin_unit_code,
			  admin_unit_candidate_codes = EXCLUDED.admin_unit_candidate_codes,
			  version = sync_error_queue.version + 1
			RETURNING id::text, occurrence_count, (xmax = 0)`,
		events.NewID(), in.Endpoint, nullable(in.JobID), in.Code, in.Message, r.parcelID, r.pv, r.ev, in.At,
		r.ilisID, r.unit, candidateCodes(in.AdminUnitCandidateCodes)).Scan(&q.ID, &q.Occurrences, &q.New)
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
		Details:       map[string]any{"error_code": in.Code, "sync_job_id": in.JobID, "parcel_id": r.parcelID},
	}, in.At)
	if err != nil {
		return err
	}
	return insertOutbox(ctx, t, queued, audit)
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
