package backoff

import (
	"testing"
	"time"
)

func TestSchedule(t *testing.T) {
	s := Schedule([]time.Duration{time.Second, time.Minute}, 0)
	if s(0) != 0 || s(1) != time.Second || s(2) != time.Minute || s(50) != time.Minute {
		t.Fatal("giữ phần tử cuối khi quá danh sách, không giới hạn số lần")
	}
	j := Schedule([]time.Duration{time.Second}, 20)
	for range 100 {
		if d := j(1); d < time.Second || d > 1200*time.Millisecond {
			t.Fatalf("nhiễu ngoài 0..20%%: %v", d)
		}
	}
}
