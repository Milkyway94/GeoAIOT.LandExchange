package verify

import (
	"sync"
	"time"
)

// Ngưỡng chống dò quét của QT-VC5 (docs/04 mục 3.16).
const (
	delayAfterConsecutive = 10
	blockAfterPerHour     = 50
	scanWindow            = time.Hour
	blockDuration         = time.Hour
)

// Scanner đếm lần tra không thành công theo băm địa chỉ IP (QT-VC5): sau 10 lần liên tiếp thì cộng
// độ trễ tăng dần; sau 50 lần trong một giờ thì chặn một giờ và báo cảnh báo một lần.
//
// Đếm trong bộ nhớ của từng bản sao service: nhiều bản sao thì mỗi bản đếm riêng (xem báo cáo T2.3).
// Giới hạn tần suất 20/phút theo IP do API Gateway thực thi (QT-VC4, infra/gateway).
type Scanner struct {
	Step time.Duration
	Max  time.Duration

	mu    sync.Mutex
	state map[string]*ipState
}

type ipState struct {
	consecutive  int
	failures     []time.Time
	blockedUntil time.Time
}

// Decision là kết quả trước khi tra.
type Decision struct {
	Blocked bool
	// RetryAfter có khi Blocked.
	RetryAfter time.Duration
	// Delay là độ trễ cộng thêm trước khi trả lời.
	Delay time.Duration
}

// Check quyết định cho một lượt tra.
func (s *Scanner) Check(ipHash string, now time.Time) Decision {
	s.mu.Lock()
	defer s.mu.Unlock()
	st := s.state[ipHash]
	if st == nil {
		return Decision{}
	}
	if now.Before(st.blockedUntil) {
		return Decision{Blocked: true, RetryAfter: st.blockedUntil.Sub(now)}
	}
	if st.consecutive < delayAfterConsecutive {
		return Decision{}
	}
	d := time.Duration(st.consecutive-delayAfterConsecutive+1) * s.Step
	if d > s.Max {
		d = s.Max
	}
	return Decision{Delay: d}
}

// Record ghi kết quả một lượt tra; trả true đúng một lần khi IP vừa bị chặn (để sinh cảnh báo).
func (s *Scanner) Record(ipHash string, valid bool, now time.Time) (justBlocked bool, failuresLastHour int) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.state == nil {
		s.state = map[string]*ipState{}
	}
	st := s.state[ipHash]
	if valid {
		if st != nil {
			st.consecutive = 0
		}
		return false, 0
	}
	if st == nil {
		st = &ipState{}
		s.state[ipHash] = st
	}
	st.consecutive++
	cut := now.Add(-scanWindow)
	kept := st.failures[:0]
	for _, t := range st.failures {
		if t.After(cut) {
			kept = append(kept, t)
		}
	}
	st.failures = append(kept, now)
	if len(st.failures) >= blockAfterPerHour && !now.Before(st.blockedUntil) {
		st.blockedUntil = now.Add(blockDuration)
		return true, len(st.failures)
	}
	return false, len(st.failures)
}

// Prune bỏ trạng thái đã hết hạn để bộ nhớ không tăng mãi.
func (s *Scanner) Prune(now time.Time) {
	s.mu.Lock()
	defer s.mu.Unlock()
	cut := now.Add(-scanWindow)
	for k, st := range s.state {
		last := time.Time{}
		if n := len(st.failures); n > 0 {
			last = st.failures[n-1]
		}
		if now.After(st.blockedUntil) && last.Before(cut) {
			delete(s.state, k)
		}
	}
}
