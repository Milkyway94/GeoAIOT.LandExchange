package ilis

import (
	"sync"
	"time"
)

// CircuitState lấy đúng miền giá trị chk_endpoint_circuit (closed, open, half_open).
type CircuitState string

// Trạng thái bộ ngắt mạch.
const (
	CircuitClosed   CircuitState = "closed"
	CircuitOpen     CircuitState = "open"
	CircuitHalfOpen CircuitState = "half_open"
)

// Breaker là bộ ngắt mạch đơn giản: mở sau threshold lỗi vận chuyển liên tiếp (mỗi lỗi là một
// thao tác đã hết thử lại), nửa mở sau openFor, đóng lại khi lời gọi thăm dò thành công.
// CẦN CHỐT: CC-79 — ngưỡng và thời gian mở chưa có trong tài liệu, lấy từ cấu hình bắt buộc.
type Breaker struct {
	mu        sync.Mutex
	threshold int
	openFor   time.Duration
	now       func() time.Time
	state     CircuitState
	failures  int
	openedAt  time.Time
	probing   bool
	onChange  func(CircuitState)
}

// NewBreaker dựng bộ ngắt mạch. onChange (có thể nil) được gọi khi trạng thái đổi, ngoài khoá.
func NewBreaker(threshold int, openFor time.Duration, now func() time.Time, onChange func(CircuitState)) *Breaker {
	if now == nil {
		now = time.Now
	}
	return &Breaker{threshold: threshold, openFor: openFor, now: now, state: CircuitClosed, onChange: onChange}
}

// Allow cho biết được gọi ra không. Ở nửa mở chỉ cho một lời gọi thăm dò.
func (b *Breaker) Allow() bool {
	b.mu.Lock()
	changed := false
	defer func() {
		st := b.state
		b.mu.Unlock()
		if changed && b.onChange != nil {
			b.onChange(st)
		}
	}()
	switch b.state {
	case CircuitClosed:
		return true
	case CircuitOpen:
		if b.now().Sub(b.openedAt) < b.openFor {
			return false
		}
		b.state, b.probing, changed = CircuitHalfOpen, true, true
		return true
	default: // half_open
		if b.probing {
			return false
		}
		b.probing = true
		return true
	}
}

// Success ghi một thao tác thành công (kể cả not_found: đối tác vẫn trả lời).
func (b *Breaker) Success() {
	b.mu.Lock()
	changed := b.state != CircuitClosed
	b.state, b.failures, b.probing = CircuitClosed, 0, false
	st := b.state
	b.mu.Unlock()
	if changed && b.onChange != nil {
		b.onChange(st)
	}
}

// Failure ghi một thao tác lỗi vận chuyển đã hết thử lại.
func (b *Breaker) Failure() {
	b.mu.Lock()
	b.failures++
	changed := false
	if b.state == CircuitHalfOpen || b.failures >= b.threshold {
		changed = b.state != CircuitOpen
		b.state, b.openedAt, b.probing = CircuitOpen, b.now(), false
	}
	st := b.state
	b.mu.Unlock()
	if changed && b.onChange != nil {
		b.onChange(st)
	}
}

// Release trả quyền thăm dò khi lời gọi nửa mở kết thúc mà không xác định được (lỗi khác
// transport), để lời gọi sau thăm dò lại.
func (b *Breaker) Release() {
	b.mu.Lock()
	b.probing = false
	b.mu.Unlock()
}

// State trả trạng thái hiện tại và thời điểm mở.
func (b *Breaker) State() (CircuitState, time.Time) {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.state, b.openedAt
}
