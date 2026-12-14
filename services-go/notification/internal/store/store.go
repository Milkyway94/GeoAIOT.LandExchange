// Package store đọc ghi schema notification bằng tài khoản svc_notification (db/notification
// V002, V003): notification, notification_dedup_key, notification_template(_version), outbox_event.
// Không có quyền DELETE.
//
// Chống gửi trùng (db/notification V003 mục 2): notification_dedup_key không phân vùng, khoá
// chính dedup_key. Claim chèn khoá trước (ON CONFLICT DO NOTHING) rồi mới chèn dòng notification
// trong cùng giao dịch; không chèn được khoá thì đọc lại dòng đã có. Hai bản giao trùng chạy song
// song: bản sau chờ khoá chính của bản trước, rồi thấy khoá đã có.
package store

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/google/uuid"
	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"
)

// Trạng thái: enum notification_status (db/notification V001).
const (
	StatusQueued    = "queued"
	StatusSent      = "sent"
	StatusDelivered = "delivered"
	StatusFailed    = "failed"
	StatusRead      = "read"
)

// ErrNotFound là không có thông báo thuộc người nhận này.
var ErrNotFound = errors.New("không có thông báo")

// Store bọc pool kết nối.
type Store struct {
	pool *pgxpool.Pool
}

// Open mở pool và kiểm kết nối.
func Open(ctx context.Context, url string) (*Store, error) {
	cfg, err := pgxpool.ParseConfig(url)
	if err != nil {
		return nil, fmt.Errorf("đọc chuỗi kết nối PostgreSQL: %w", err)
	}
	pool, err := pgxpool.NewWithConfig(ctx, cfg)
	if err != nil {
		return nil, fmt.Errorf("mở pool PostgreSQL: %w", err)
	}
	if err := pool.Ping(ctx); err != nil {
		pool.Close()
		return nil, fmt.Errorf("kết nối PostgreSQL: %w", err)
	}
	return &Store{pool: pool}, nil
}

// Close đóng pool.
func (s *Store) Close() { s.pool.Close() }

// Ping kiểm kết nối (readiness).
func (s *Store) Ping(ctx context.Context) error { return s.pool.Ping(ctx) }

// Recipient là người nhận: Kind "citizen" hoặc "officer" (chk_notif_recipient_kind).
type Recipient struct {
	Kind string
	ID   string
}

// New là dữ liệu một thông báo mới.
type New struct {
	Recipient    Recipient
	TemplateCode string
	// TemplateVersionNo là phiên bản mẫu đã dựng title, body (notification.template_version_no).
	TemplateVersionNo int
	Channel           string
	Topic             string
	Title             string
	Body              string
	CaseID            *string
	DeepLink          *string
	DedupKey          string
}

// Claimed là dòng thông báo ứng với dedup_key sau Claim.
type Claimed struct {
	ID         string
	CreatedAt  time.Time
	Status     string
	RetryCount int
	// Inserted = true khi dòng vừa được chèn ở lần gọi này.
	Inserted bool
}

// Done cho biết thông báo đã gửi xong, không gửi lại.
func (c Claimed) Done() bool {
	return c.Status == StatusSent || c.Status == StatusDelivered || c.Status == StatusRead
}

func recipientColumns(r Recipient) (citizen, officer *string, err error) {
	switch r.Kind {
	case "citizen":
		return &r.ID, nil, nil
	case "officer":
		return nil, &r.ID, nil
	}
	return nil, nil, fmt.Errorf("recipient_kind không hợp lệ: %q", r.Kind)
}

// Claim lấy dòng thông báo theo dedup_key, chèn mới nếu chưa có. Thông báo trong ứng dụng
// chèn thẳng ở trạng thái delivered (bản ghi chính là thông báo).
func (s *Store) Claim(ctx context.Context, n New) (Claimed, error) {
	citizen, officer, err := recipientColumns(n.Recipient)
	if err != nil {
		return Claimed{}, err
	}
	if n.TemplateVersionNo < 1 {
		return Claimed{}, fmt.Errorf("thiếu template_version_no")
	}
	id, err := uuid.NewV7()
	if err != nil {
		return Claimed{}, fmt.Errorf("sinh mã thông báo: %w", err)
	}
	var out Claimed
	err = pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		var createdAt time.Time
		err := tx.QueryRow(ctx, `INSERT INTO notification.notification_dedup_key (dedup_key, notification_id, notification_created_at)
			VALUES ($1, $2::uuid, now()) ON CONFLICT (dedup_key) DO NOTHING RETURNING notification_created_at`,
			n.DedupKey, id.String()).Scan(&createdAt)
		if errors.Is(err, pgx.ErrNoRows) {
			return existing(ctx, tx, n.DedupKey, &out)
		}
		if err != nil {
			return fmt.Errorf("ghi khoá chống trùng: %w", err)
		}
		status := StatusQueued
		if n.Channel == "in_app" {
			status = StatusDelivered
		}
		out.Inserted = true
		return tx.QueryRow(ctx, `INSERT INTO notification.notification
			(id, created_at, recipient_kind, recipient_citizen_id, recipient_officer_id, template_code, template_version_no,
			 channel, topic, title, body, case_id, deep_link, status, dedup_key, sent_at, delivered_at)
			VALUES ($1::uuid, $2, $3, $4::uuid, $5::uuid, $6, $7, $8::common.notification_channel, $9, $10, $11, $12::uuid, $13,
			 $14::notification.notification_status, $15,
			 CASE WHEN $16::boolean THEN now() END, CASE WHEN $16::boolean THEN now() END)
			RETURNING id::text, created_at, status::text, retry_count`,
			id.String(), createdAt, n.Recipient.Kind, citizen, officer, n.TemplateCode, n.TemplateVersionNo, n.Channel, n.Topic,
			n.Title, n.Body, n.CaseID, n.DeepLink, status, n.DedupKey, status == StatusDelivered).
			Scan(&out.ID, &out.CreatedAt, &out.Status, &out.RetryCount)
	})
	if err != nil {
		return Claimed{}, fmt.Errorf("ghi thông báo: %w", err)
	}
	return out, nil
}

// existing đọc dòng notification ứng với khoá chống trùng đã có.
func existing(ctx context.Context, tx pgx.Tx, key string, out *Claimed) error {
	err := tx.QueryRow(ctx, `SELECT n.id::text, n.created_at, n.status::text, n.retry_count
		FROM notification.notification_dedup_key k
		JOIN notification.notification n ON n.id = k.notification_id AND n.created_at = k.notification_created_at
		WHERE k.dedup_key = $1`, key).Scan(&out.ID, &out.CreatedAt, &out.Status, &out.RetryCount)
	if err != nil {
		return fmt.Errorf("đọc thông báo theo khoá chống trùng: %w", err)
	}
	return nil
}

// EnsurePartitions gọi notification.ensure_notification_partitions (db/notification V003 mục 4):
// tạo phân vùng tháng hiện tại và monthsAhead tháng kế. Trả số phân vùng vừa tạo.
func (s *Store) EnsurePartitions(ctx context.Context, monthsAhead int) (int, error) {
	var n int
	if err := s.pool.QueryRow(ctx, `SELECT notification.ensure_notification_partitions($1)`, monthsAhead).Scan(&n); err != nil {
		return 0, fmt.Errorf("tạo phân vùng notification: %w", err)
	}
	return n, nil
}

// DefaultPartitionRows đếm dòng trong phân vùng DEFAULT (phải bằng 0 khi vận hành bình thường).
func (s *Store) DefaultPartitionRows(ctx context.Context) (int, error) {
	var n int
	if err := s.pool.QueryRow(ctx, `SELECT count(*) FROM notification.notification WHERE tableoid = 'notification.notification_default'::regclass`).Scan(&n); err != nil {
		return 0, fmt.Errorf("đếm phân vùng DEFAULT: %w", err)
	}
	return n, nil
}

// MarkSent ghi đã gửi tới nhà cung cấp.
func (s *Store) MarkSent(ctx context.Context, c Claimed) error {
	_, err := s.pool.Exec(ctx, `UPDATE notification.notification
		SET status = 'sent', sent_at = now(), failure_message = NULL, version = version + 1
		WHERE id = $1::uuid AND created_at = $2 AND status IN ('queued', 'failed')`, c.ID, c.CreatedAt)
	if err != nil {
		return fmt.Errorf("ghi trạng thái sent: %w", err)
	}
	return nil
}

// MarkFailed ghi một lần gửi lỗi. message phải đã che dữ liệu cá nhân.
func (s *Store) MarkFailed(ctx context.Context, c Claimed, message string) error {
	_, err := s.pool.Exec(ctx, `UPDATE notification.notification
		SET status = 'failed', failure_message = $3, retry_count = LEAST(retry_count + 1, 32767), version = version + 1
		WHERE id = $1::uuid AND created_at = $2 AND status IN ('queued', 'failed')`, c.ID, c.CreatedAt, message)
	if err != nil {
		return fmt.Errorf("ghi trạng thái failed: %w", err)
	}
	return nil
}
