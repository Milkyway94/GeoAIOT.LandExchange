package ingest

import "context"

// AuditSeener là phần store khử trùng.
type AuditSeener interface {
	AuditSeen(ctx context.Context, eventID string) (bool, error)
}

// Dedup hiện thực dedup.Store của libs/go trên chính audit_log (source_event_id, chỉ mục
// uq_audit_source_event): sự kiện đã có dòng audit_log là đã xử lý. Bền hơn khoá Redis 24 giờ
// và không cần thêm hạ tầng. MarkDone không làm gì vì dòng audit_log ghi trong cùng giao dịch
// với chuỗi băm đã là dấu "xong".
type Dedup struct {
	Store AuditSeener
}

// Seen cho biết sự kiện đã ghi.
func (d Dedup) Seen(ctx context.Context, key string) (bool, error) {
	return d.Store.AuditSeen(ctx, key)
}

// MarkDone không làm gì (xem Dedup).
func (Dedup) MarkDone(context.Context, string) error { return nil }
