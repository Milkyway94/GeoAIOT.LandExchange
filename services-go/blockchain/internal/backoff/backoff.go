// Package backoff tính giãn cách thử lại không giới hạn số lần: lần thử thứ n dùng phần tử n của
// danh sách, quá cuối danh sách thì giữ phần tử cuối; cộng nhiễu ngẫu nhiên 0..jitter phần trăm.
package backoff

import (
	"math/rand/v2"
	"time"
)

// Schedule trả hàm giãn cách theo số lần đã thử (bắt đầu từ 1).
func Schedule(steps []time.Duration, jitterPercent int) func(attempt int) time.Duration {
	return func(attempt int) time.Duration {
		if len(steps) == 0 || attempt < 1 {
			return 0
		}
		i := attempt - 1
		if i >= len(steps) {
			i = len(steps) - 1
		}
		d := steps[i]
		if jitterPercent > 0 {
			d += time.Duration(rand.Int64N(int64(d)*int64(jitterPercent)/100 + 1)) //nolint:gosec // nhiễu giãn cách, không phải mật mã
		}
		return d
	}
}
