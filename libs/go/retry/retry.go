// Package retry chứa chính sách thử lại dùng chung cho consumer Kafka và RabbitMQ.
//
// QT-E2 (docs/04 mục 4.2; consumer_policy trong contracts/events/catalog.yaml và
// rabbitmq.yaml): thất bại sau 5 lần thử lại thì vào dead letter, không bỏ thông điệp. Tổng
// số lần xử lý là 1 lần đầu cộng MaxRetries lần thử lại.
package retry

import (
	"context"
	"errors"
	"time"
)

// MaxRetries là max_retries trong consumer_policy.
const MaxRetries = 5

// Backoff trả thời gian chờ trước lần thử lại thứ attempt (bắt đầu từ 1).
//
// CẦN CHỐT: EV-04 — giãn cách giữa các lần thử lại chưa có trong hợp đồng
// (retry_backoff: null). Thư viện không đặt giá trị mặc định: Backoff nil nghĩa là thử lại
// ngay, service tự truyền giá trị khi đã chốt.
type Backoff func(attempt int) time.Duration

// Wait chờ theo b cho lần thử attempt; trả lỗi khi ctx huỷ.
func Wait(ctx context.Context, b Backoff, attempt int) error {
	if b == nil {
		return ctx.Err()
	}
	d := b(attempt)
	if d <= 0 {
		return ctx.Err()
	}
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-ctx.Done():
		return ctx.Err()
	case <-t.C:
		return nil
	}
}

type permanentError struct{ err error }

func (p *permanentError) Error() string { return "lỗi không thử lại: " + p.err.Error() }
func (p *permanentError) Unwrap() error { return p.err }

// Permanent đánh dấu lỗi không thử lại được (dữ liệu sai, vi phạm hợp đồng): thông điệp vào
// dead letter ngay, không tốn năm lần thử.
func Permanent(err error) error {
	if err == nil {
		return nil
	}
	return &permanentError{err: err}
}

// IsPermanent cho biết lỗi có được đánh dấu Permanent không.
func IsPermanent(err error) bool {
	var p *permanentError
	return errors.As(err, &p)
}
