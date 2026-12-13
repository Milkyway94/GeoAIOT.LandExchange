package tsa

import (
	"context"
	"sync"
	"time"
)

// Stamper cấp dấu thời gian RFC 3161 trên một mã băm SHA-256.
type Stamper interface {
	Stamp(ctx context.Context, digest []byte) (Stamp, error)
}

// LinkStamper lấy dấu thời gian riêng cho một mắt chuỗi băm nội bộ khi TSA phản hồi được, và không
// bao giờ chặn việc ghi mắt chuỗi (docs/05 mục 5.17 dòng "TSA không phản hồi — mắt chuỗi băm nội
// bộ", docs/09 mục 9.6 lớp 1, task T2.C11, CC-193): TSA ngừng hay trả phản hồi không qua kiểm thì
// TryStamp trả nil, mắt chuỗi ghi ngay không kèm token; thời điểm của mắt đó được chứng nhận bằng dấu
// mức lô trên merkle_root (tác vụ đóng dấu lô của anchoring.Worker), không đóng dấu bổ sung vào mắt
// đã ghi.
//
// Sau một lần TSA lỗi, LinkStamper không gọi TSA cho mắt chuỗi trong Cooldown để mỗi sự kiện không
// phải chờ hết thời hạn gọi TSA khi TSA treo. Cooldown chỉ ảnh hưởng dấu riêng của mắt chuỗi, không
// ảnh hưởng việc ghi mốc: lô vẫn tạo, vẫn chờ dấu mức lô mới được xác nhận (ràng buộc 6).
type LinkStamper struct {
	TSA Stamper
	// Cooldown là thời gian bỏ qua lời gọi TSA cho mắt chuỗi sau một lần lỗi; 0 thì lần nào cũng gọi.
	Cooldown time.Duration
	// Now thay đồng hồ trong kiểm thử.
	Now func() time.Time

	mu        sync.Mutex
	downUntil time.Time
}

func (l *LinkStamper) now() time.Time {
	if l.Now != nil {
		return l.Now()
	}
	return time.Now()
}

// TryStamp trả dấu thời gian của digest, hoặc nil khi TSA đang ngừng. cause là lỗi TSA (để ghi nhật
// ký), nil khi có dấu hoặc khi đang trong thời gian bỏ qua. Lỗi do ctx bị huỷ trả về qua cause cùng
// st nil; người gọi kiểm ctx.Err() trước khi ghi.
func (l *LinkStamper) TryStamp(ctx context.Context, digest []byte) (st *Stamp, cause error) {
	l.mu.Lock()
	skip := l.now().Before(l.downUntil)
	l.mu.Unlock()
	if skip {
		return nil, nil
	}
	s, err := l.TSA.Stamp(ctx, digest)
	if err != nil {
		if ctx.Err() == nil {
			l.mu.Lock()
			l.downUntil = l.now().Add(l.Cooldown)
			l.mu.Unlock()
		}
		return nil, err
	}
	l.mu.Lock()
	l.downUntil = time.Time{}
	l.mu.Unlock()
	return &s, nil
}
