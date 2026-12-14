package store

import (
	"context"
	"errors"
	"fmt"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"gddd-cantho/services-go/blockchain/internal/canon"
)

// AlertActionPrefix là tiền tố action_code của dòng audit_log ghi từ security.alert_raised
// (docs/09 mục 9.5, danh mục mã cảnh báo): security.alert.<alert_code>.
const AlertActionPrefix = "security.alert."

// AlertFilter là bộ lọc GET /admin/audit-logs/security-alerts.
type AlertFilter struct {
	// Reviewed: nil không lọc; false chỉ cảnh báo chưa ghi nhận; true chỉ cảnh báo đã ghi nhận.
	Reviewed  *bool
	Severity  *string
	AlertCode *string
	From, To  *time.Time
	After     *AuditCursor
	Limit     int
}

// AlertReview là một dòng security_alert_review.
type AlertReview struct {
	ReviewedBy string
	ReviewedAt time.Time
	Outcome    string
	Note       string
}

// SecurityAlert là một dòng audit_log cảnh báo kèm ghi nhận (nếu có).
type SecurityAlert struct {
	AuditEntry
	SourceService string
	Review        *AlertReview
}

const alertSelect = `SELECT a.id::text, a.occurred_at, a.category::text, a.action_code, a.action_label, a.actor_kind,
	a.actor_label, a.actor_role_code, a.target_type, a.target_id::text, a.target_label, a.result::text, a.admin_unit_code,
	host(a.client_ip), a.request_id, a.is_sensitive, a.details, a.source_service,
	r.reviewed_by::text, r.reviewed_at, r.outcome, r.note
	FROM blockchain.audit_log a
	LEFT JOIN blockchain.security_alert_review r ON r.audit_log_id = a.id AND r.audit_occurred_at = a.occurred_at`

// alertOnly: dòng cảnh báo là dòng có action_code security.alert.* VÀ mang source_event_id (ghi từ sự kiện).
const alertOnly = `a.action_code LIKE 'security.alert.%' AND a.source_event_id IS NOT NULL`

func scanAlert(row pgx.Row) (SecurityAlert, error) {
	var a SecurityAlert
	var details []byte
	var by, outcome, note *string
	var at *time.Time
	err := row.Scan(&a.ID, &a.OccurredAt, &a.Category, &a.ActionCode, &a.ActionLabel, &a.ActorKind, &a.ActorLabel,
		&a.ActorRoleCode, &a.TargetType, &a.TargetID, &a.TargetLabel, &a.Result, &a.AdminUnitCode, &a.ClientIP,
		&a.RequestID, &a.IsSensitive, &details, &a.SourceService, &by, &at, &outcome, &note)
	a.Details = details
	if err == nil && by != nil && at != nil && outcome != nil && note != nil {
		a.Review = &AlertReview{ReviewedBy: *by, ReviewedAt: *at, Outcome: *outcome, Note: *note}
	}
	return a, err
}

// ListSecurityAlerts trả tối đa f.Limit cảnh báo trong phạm vi theo (occurred_at, id) giảm dần, kèm cờ còn trang.
func (s *Store) ListSecurityAlerts(ctx context.Context, sc AuditScope, f AlertFilter) ([]SecurityAlert, bool, error) {
	a := &sqlArgs{}
	conds := []string{alertOnly, sc.where(a)}
	if f.Reviewed != nil {
		if *f.Reviewed {
			conds = append(conds, "r.id IS NOT NULL")
		} else {
			conds = append(conds, "r.id IS NULL")
		}
	}
	if f.Severity != nil {
		conds = append(conds, "a.details->>'severity' = "+a.add(*f.Severity))
	}
	if f.AlertCode != nil {
		conds = append(conds, "a.action_code = "+a.add(AlertActionPrefix+*f.AlertCode))
	}
	if f.From != nil {
		conds = append(conds, "a.occurred_at >= "+a.add(*f.From))
	}
	if f.To != nil {
		conds = append(conds, "a.occurred_at < "+a.add(*f.To))
	}
	if f.After != nil {
		conds = append(conds, "(a.occurred_at, a.id) < ("+a.add(f.After.OccurredAt)+", "+a.add(f.After.ID)+"::uuid)")
	}
	q := alertSelect + " WHERE " + strings.Join(conds, " AND ") +
		" ORDER BY a.occurred_at DESC, a.id DESC LIMIT " + a.add(f.Limit+1)
	rows, err := s.read.Query(ctx, q, a.vals...)
	if err != nil {
		return nil, false, fmt.Errorf("đọc cảnh báo bảo mật: %w", err)
	}
	defer rows.Close()
	var out []SecurityAlert
	for rows.Next() {
		al, err := scanAlert(rows)
		if err != nil {
			return nil, false, err
		}
		out = append(out, al)
	}
	if err := rows.Err(); err != nil {
		return nil, false, err
	}
	more := len(out) > f.Limit
	if more {
		out = out[:f.Limit]
	}
	return out, more, nil
}

// CountSecurityAlerts đếm dòng cảnh báo (action_code security.alert.*) có occurred_at trong [from, to)
// trong phạm vi cảnh báo của người gọi, kể cả cảnh báo đã ghi nhận đã xem (anomaly_alert_count,
// docs/04 mục 3.13, đề xuất T2.C5; CẦN CHỐT: CC-182 — đếm phát sinh trong ngày hay chưa xử lý).
func (s *Store) CountSecurityAlerts(ctx context.Context, sc AuditScope, from, to time.Time) (int64, error) {
	a := &sqlArgs{}
	where := sc.where(a)
	q := `SELECT count(*) FROM blockchain.audit_log a WHERE ` + alertOnly + ` AND ` + where +
		` AND a.occurred_at >= ` + a.add(from) + ` AND a.occurred_at < ` + a.add(to)
	var n int64
	if err := s.read.QueryRow(ctx, q, a.vals...).Scan(&n); err != nil {
		return 0, fmt.Errorf("đếm cảnh báo bảo mật: %w", err)
	}
	return n, nil
}

// GetSecurityAlert trả một cảnh báo trong phạm vi; ErrNotFound khi không có, ngoài phạm vi hoặc dòng
// audit_log đó không phải cảnh báo.
func (s *Store) GetSecurityAlert(ctx context.Context, sc AuditScope, id string) (SecurityAlert, error) {
	return getAlert(ctx, s.read, sc, id)
}

func getAlert(ctx context.Context, q querier, sc AuditScope, id string) (SecurityAlert, error) {
	a := &sqlArgs{}
	where := sc.where(a)
	sql := alertSelect + " WHERE " + alertOnly + " AND a.id = " + a.add(id) + "::uuid AND " + where +
		" ORDER BY a.occurred_at LIMIT 1"
	al, err := scanAlert(q.QueryRow(ctx, sql, a.vals...))
	if errors.Is(err, pgx.ErrNoRows) {
		return SecurityAlert{}, ErrNotFound
	}
	if err != nil {
		return SecurityAlert{}, fmt.Errorf("đọc cảnh báo bảo mật: %w", err)
	}
	return al, nil
}

// AlertAck là một lần ghi nhận đã xem cảnh báo.
type AlertAck struct {
	AuditLogID string
	ReviewedBy string
	Outcome    string
	Note       string
}

// AcknowledgeAlert ghi một dòng security_alert_review và dòng audit_log của chính thao tác (data_access)
// trong CÙNG một giao dịch, rồi trả cảnh báo kèm ghi nhận. Cảnh báo không có, ngoài phạm vi: ErrNotFound.
// Đã ghi nhận: lỗi 23505 của uq_sar_audit (bên gọi dịch bằng apperr/pgerr thành 409 CONFLICT_DUPLICATE).
func (s *Store) AcknowledgeAlert(ctx context.Context, sc AuditScope, ack AlertAck, log canon.AuditRow) (SecurityAlert, error) {
	hash, err := canon.AuditHash(log)
	if err != nil {
		return SecurityAlert{}, err
	}
	var out SecurityAlert
	err = s.tx(ctx, func(t pgx.Tx) error {
		al, err := getAlert(ctx, t, sc, ack.AuditLogID)
		if err != nil {
			return err
		}
		if _, err := t.Exec(ctx, `INSERT INTO blockchain.security_alert_review
			(audit_log_id, audit_occurred_at, reviewed_by, outcome, note) VALUES ($1::uuid, $2, $3::uuid, $4, $5)`,
			al.ID, al.OccurredAt, ack.ReviewedBy, ack.Outcome, ack.Note); err != nil {
			return fmt.Errorf("ghi nhận cảnh báo: %w", err)
		}
		if _, err := insertAuditRow(ctx, t, log, hash, nil, nil); err != nil {
			return err
		}
		out, err = getAlert(ctx, t, sc, ack.AuditLogID)
		return err
	})
	return out, err
}
