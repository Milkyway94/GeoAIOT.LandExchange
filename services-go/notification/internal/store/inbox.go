package store

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"
)

// InboxItem là một thông báo trong ứng dụng hiển thị cho người nhận.
type InboxItem struct {
	ID           string `json:"id"`
	TemplateCode string `json:"template_code"`
	// TemplateVersionNo rỗng với dòng tạo trước T2.C2.
	TemplateVersionNo *int       `json:"template_version_no"`
	Topic             string     `json:"topic"`
	Title             string     `json:"title"`
	Body              string     `json:"body"`
	CaseID            *string    `json:"case_id"`
	DeepLink          *string    `json:"deep_link"`
	Status            string     `json:"status"`
	CreatedAt         time.Time  `json:"created_at"`
	ReadAt            *time.Time `json:"read_at"`
}

// recipientFilter là điều kiện phạm vi người nhận ở tầng truy vấn: chỉ dòng của đúng người này.
func recipientFilter(r Recipient) (string, error) {
	switch r.Kind {
	case "citizen":
		return "recipient_citizen_id = $1::uuid", nil
	case "officer":
		return "recipient_officer_id = $1::uuid", nil
	}
	return "", fmt.Errorf("recipient_kind không hợp lệ: %q", r.Kind)
}

const inboxColumns = `id::text, template_code, template_version_no, topic, title, body, case_id::text, deep_link, status::text, created_at, read_at`

func scanItem(row pgx.Row) (InboxItem, error) {
	var it InboxItem
	err := row.Scan(&it.ID, &it.TemplateCode, &it.TemplateVersionNo, &it.Topic, &it.Title, &it.Body, &it.CaseID, &it.DeepLink, &it.Status, &it.CreatedAt, &it.ReadAt)
	return it, err
}

// ListInbox trả thông báo trong ứng dụng của người nhận, mới nhất trước, và tổng số.
func (s *Store) ListInbox(ctx context.Context, r Recipient, unreadOnly bool, limit, offset int) ([]InboxItem, int, error) {
	where, err := recipientFilter(r)
	if err != nil {
		return nil, 0, err
	}
	where += " AND channel = 'in_app' AND deleted_at IS NULL"
	if unreadOnly {
		where += " AND read_at IS NULL"
	}
	var total int
	if err := s.pool.QueryRow(ctx, `SELECT count(*) FROM notification.notification WHERE `+where, r.ID).Scan(&total); err != nil {
		return nil, 0, fmt.Errorf("đếm thông báo: %w", err)
	}
	rows, err := s.pool.Query(ctx, `SELECT `+inboxColumns+` FROM notification.notification WHERE `+where+
		` ORDER BY created_at DESC, id LIMIT $2 OFFSET $3`, r.ID, limit, offset)
	if err != nil {
		return nil, 0, fmt.Errorf("đọc thông báo: %w", err)
	}
	defer rows.Close()
	items := []InboxItem{}
	for rows.Next() {
		it, err := scanItem(rows)
		if err != nil {
			return nil, 0, fmt.Errorf("đọc thông báo: %w", err)
		}
		items = append(items, it)
	}
	return items, total, rows.Err()
}

// MarkRead đánh dấu đã đọc một thông báo của đúng người nhận. Đọc lại lần hai không đổi read_at.
// Thông báo của người khác trả ErrNotFound (không phân biệt với không tồn tại).
func (s *Store) MarkRead(ctx context.Context, r Recipient, id string) (InboxItem, error) {
	where, err := recipientFilter(r)
	if err != nil {
		return InboxItem{}, err
	}
	where += " AND id = $2::uuid AND channel = 'in_app' AND deleted_at IS NULL"
	it, err := scanItem(s.pool.QueryRow(ctx, `UPDATE notification.notification
		SET status = 'read', read_at = now(), version = version + 1
		WHERE `+where+` AND read_at IS NULL RETURNING `+inboxColumns, r.ID, id))
	if err == nil {
		return it, nil
	}
	if !errors.Is(err, pgx.ErrNoRows) {
		return InboxItem{}, fmt.Errorf("đánh dấu đã đọc: %w", err)
	}
	it, err = scanItem(s.pool.QueryRow(ctx, `SELECT `+inboxColumns+` FROM notification.notification WHERE `+where, r.ID, id))
	if errors.Is(err, pgx.ErrNoRows) {
		return InboxItem{}, ErrNotFound
	}
	if err != nil {
		return InboxItem{}, fmt.Errorf("đọc thông báo: %w", err)
	}
	return it, nil
}
