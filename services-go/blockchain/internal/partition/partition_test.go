package partition

import (
	"context"
	"errors"
	"io"
	"log/slog"
	"testing"
	"time"
)

func month(y int, m time.Month) time.Time { return time.Date(y, m, 1, 0, 0, 0, 0, time.UTC) }

func TestCountAheadUsesHoChiMinhMonth(t *testing.T) {
	months := []time.Time{month(2026, 12), month(2027, 1), month(2027, 2), month(2027, 4)}
	// 31/12/2026 18:00 UTC là 01/01/2027 01:00 giờ +07: tháng hiện tại là 01/2027.
	cur, ahead := CountAhead(time.Date(2026, 12, 31, 18, 0, 0, 0, time.UTC), months)
	if !cur || ahead != 1 {
		t.Fatalf("tháng 01/2027 có, phía trước liên tiếp 1 tháng (02/2027; 03/2027 thiếu): %v %d", cur, ahead)
	}
	cur, ahead = CountAhead(time.Date(2026, 12, 10, 0, 0, 0, 0, time.UTC), months)
	if !cur || ahead != 2 {
		t.Fatalf("tháng 12/2026: %v %d", cur, ahead)
	}
	if cur, _ := CountAhead(time.Date(2027, 3, 10, 0, 0, 0, 0, time.UTC), months); cur {
		t.Fatal("tháng 03/2027 chưa có phân vùng")
	}
}

type fakeStore struct {
	months      []time.Time
	defaultRows int64
	ensureErr   error
	calls       []int
}

func (f *fakeStore) EnsureAuditLogPartitions(_ context.Context, n int) (int, error) {
	f.calls = append(f.calls, n)
	return 1, f.ensureErr
}
func (f *fakeStore) AuditLogPartitionMonths(context.Context) ([]time.Time, error) {
	return f.months, nil
}
func (f *fakeStore) AuditLogDefaultRows(context.Context) (int64, error) { return f.defaultRows, nil }

func TestRunOnce(t *testing.T) {
	now := func() time.Time { return time.Date(2026, 12, 13, 3, 0, 0, 0, time.UTC) }
	st := &fakeStore{months: []time.Time{month(2026, 12), month(2027, 1), month(2027, 2), month(2027, 3)}}
	m := &Maintainer{Store: st, Logger: slog.New(slog.NewTextHandler(io.Discard, nil)), Now: now}
	rep, err := m.RunOnce(context.Background())
	if err != nil || !rep.Healthy() || rep.Ahead != 3 || len(st.calls) != 1 || st.calls[0] != MonthsAhead {
		t.Fatalf("đủ phân vùng, gọi hàm với 3 tháng tới: %+v %v %v", rep, err, st.calls)
	}
	st.defaultRows = 2
	if rep, _ := m.RunOnce(context.Background()); rep.Healthy() {
		t.Fatal("DEFAULT có dòng là sự cố vận hành")
	}
	st.defaultRows = 0
	st.months = st.months[:2]
	if rep, _ := m.RunOnce(context.Background()); rep.Healthy() || rep.Ahead != 1 {
		t.Fatalf("dưới hai tháng phía trước phải cảnh báo: %+v", rep)
	}
	st.ensureErr = errors.New("CSDL")
	if _, err := m.RunOnce(context.Background()); err == nil {
		t.Fatal("lỗi tạo phân vùng phải trả về")
	}
}
