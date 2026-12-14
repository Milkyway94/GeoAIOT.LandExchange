package store

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// SyncJob là một dòng sync_job.
type SyncJob struct {
	ID             string
	EndpointCode   string
	JobType        string
	TriggerKind    string
	TriggeredBy    *string
	Status         string
	StartedAt      *time.Time
	FinishedAt     *time.Time
	RecordsRead    int
	RecordsMatched int
	RecordsUpdated int
	RecordsError   int
	CursorFrom     *string
	CursorTo       *string
	ErrorSummary   *string
	CreatedAt      time.Time
	Version        int
}

const syncJobCols = `id::text, endpoint_code, job_type::text, trigger_kind, triggered_by::text, status::text,
  started_at, finished_at, records_read, records_matched, records_updated, records_error, cursor_from,
  cursor_to, error_summary, created_at, version`

func scanSyncJob(row pgx.Row) (SyncJob, error) {
	var j SyncJob
	err := row.Scan(&j.ID, &j.EndpointCode, &j.JobType, &j.TriggerKind, &j.TriggeredBy, &j.Status,
		&j.StartedAt, &j.FinishedAt, &j.RecordsRead, &j.RecordsMatched, &j.RecordsUpdated, &j.RecordsError,
		&j.CursorFrom, &j.CursorTo, &j.ErrorSummary, &j.CreatedAt, &j.Version)
	return j, err
}

// ListSyncJobs trả một trang lịch sử phiên đồng bộ, mới nhất trước, và tổng số.
//
// Toàn thành phố, không lọc theo phường xã (CC-184, task T2.C6, đề xuất): sync_job là phiên kỹ thuật
// của đầu nối, không có cột địa bàn, không chứa hồ sơ hay dữ liệu cá nhân. Quyền integration.log.read
// kiểm ở tầng API.
func (s *Store) ListSyncJobs(ctx context.Context, sc Scope, page, pageSize int) ([]SyncJob, int, error) {
	var out []SyncJob
	total := 0
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		if err := t.QueryRow(ctx, `SELECT count(*) FROM land_parcel.sync_job`).Scan(&total); err != nil {
			return fmt.Errorf("đếm phiên đồng bộ: %w", err)
		}
		rows, err := t.Query(ctx, `SELECT `+syncJobCols+` FROM land_parcel.sync_job
			ORDER BY created_at DESC, id DESC LIMIT $1 OFFSET $2`, pageSize, (page-1)*pageSize)
		if err != nil {
			return fmt.Errorf("đọc phiên đồng bộ: %w", err)
		}
		defer rows.Close()
		for rows.Next() {
			j, err := scanSyncJob(rows)
			if err != nil {
				return fmt.Errorf("đọc dòng phiên đồng bộ: %w", err)
			}
			out = append(out, j)
		}
		return rows.Err()
	})
	return out, total, err
}

// ManualJobResult là kết quả xếp phiên thủ công.
type ManualJobResult struct {
	Job SyncJob
	// Created: false khi đã có phiên cùng loại đang chờ (queued) và phiên đó được trả lại.
	Created bool
}

// EnqueueManualJob xếp một phiên đồng bộ trigger_kind = 'manual', triggered_by = cán bộ
// (chk_sync_manual_actor). Đã có phiên cùng loại đang chờ thì trả phiên đó, không xếp trùng.
// Sự kiện kiểm toán do audit dựng, ghi trong cùng giao dịch.
func (s *Store) EnqueueManualJob(ctx context.Context, sc Scope, endpoint, jobType string,
	audit func(res ManualJobResult) ([]events.Outbox, error)) (ManualJobResult, error) {
	var res ManualJobResult
	err := s.officerTx(ctx, sc, func(t pgx.Tx) error {
		if _, err := t.Exec(ctx, `SELECT pg_advisory_xact_lock(hashtext('sync_job:' || $1))`, endpoint); err != nil {
			return fmt.Errorf("khoá xếp phiên: %w", err)
		}
		j, err := scanSyncJob(t.QueryRow(ctx, `SELECT `+syncJobCols+` FROM land_parcel.sync_job
			WHERE endpoint_code = $1 AND job_type = $2::land_parcel.sync_job_type AND status = 'queued'
			ORDER BY created_at LIMIT 1 FOR UPDATE`, endpoint, jobType))
		switch {
		case err == nil:
			res = ManualJobResult{Job: j}
		case errors.Is(err, pgx.ErrNoRows):
			j, err = scanSyncJob(t.QueryRow(ctx, `INSERT INTO land_parcel.sync_job
				(id, endpoint_code, job_type, trigger_kind, triggered_by, status)
				VALUES ($1, $2, $3::land_parcel.sync_job_type, 'manual', $4::uuid, 'queued') RETURNING `+syncJobCols,
				events.NewID(), endpoint, jobType, sc.OfficerID))
			if err != nil {
				return fmt.Errorf("tạo phiên đồng bộ thủ công: %w", err)
			}
			res = ManualJobResult{Job: j, Created: true}
		default:
			return fmt.Errorf("tìm phiên đang chờ: %w", err)
		}
		evs, err := audit(res)
		if err != nil {
			return err
		}
		return insertOutbox(ctx, t, evs...)
	})
	return res, err
}
