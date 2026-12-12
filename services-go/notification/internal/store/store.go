// Package store đọc ghi bảng notification.notification bằng tài khoản svc_notification
// (db/notification V002: SELECT, INSERT, UPDATE; không DELETE).
//
// Chống gửi trùng: chỉ mục uq_notification_dedup là (dedup_key, created_at) vì bảng phân vùng
// theo created_at, nên KHÔNG chặn được hai dòng cùng dedup_key khác thời điểm. Claim khoá tư
// vấn theo dedup_key trong giao dịch rồi tìm dòng cũ trước khi chèn: hai bản giao trùng chạy
// song song cũng chỉ ra một dòng. Xem "Cần sửa hợp đồng" trong báo cáo T2.4.
package store

import (
	"context"
	"errors"
	"fmt"
	"time"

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
	Channel      string
	Topic        string
	Title        string
	Body         string
	CaseID       *string
	DeepLink     *string
	DedupKey     string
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
	var out Claimed
	err = pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		if _, err := tx.Exec(ctx, `SELECT pg_advisory_xact_lock(hashtextextended($1, 0))`, "notification:"+n.DedupKey); err != nil {
			return fmt.Errorf("khoá dedup_key: %w", err)
		}
		err := tx.QueryRow(ctx, `SELECT id::text, created_at, status::text, retry_count FROM notification.notification
			WHERE dedup_key = $1 ORDER BY created_at LIMIT 1`, n.DedupKey).
			Scan(&out.ID, &out.CreatedAt, &out.Status, &out.RetryCount)
		if err == nil {
			return nil
		}
		if !errors.Is(err, pgx.ErrNoRows) {
			return fmt.Errorf("tìm thông báo theo dedup_key: %w", err)
		}
		status := StatusQueued
		if n.Channel == "in_app" {
			status = StatusDelivered
		}
		out.Inserted = true
		return tx.QueryRow(ctx, `INSERT INTO notification.notification
			(recipient_kind, recipient_citizen_id, recipient_officer_id, template_code, channel, topic, title, body,
			 case_id, deep_link, status, dedup_key, sent_at, delivered_at)
			VALUES ($1, $2::uuid, $3::uuid, $4, $5::common.notification_channel, $6, $7, $8, $9::uuid, $10,
			 $11::notification.notification_status, $12,
			 CASE WHEN $13::boolean THEN now() END, CASE WHEN $13::boolean THEN now() END)
			RETURNING id::text, created_at, status::text, retry_count`,
			n.Recipient.Kind, citizen, officer, n.TemplateCode, n.Channel, n.Topic, n.Title, n.Body,
			n.CaseID, n.DeepLink, status, n.DedupKey, status == StatusDelivered).
			Scan(&out.ID, &out.CreatedAt, &out.Status, &out.RetryCount)
	})
	if err != nil {
		return Claimed{}, fmt.Errorf("ghi thông báo: %w", err)
	}
	return out, nil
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
