package syncer

import (
	"context"
	"io"
	"log/slog"
	"strings"
	"testing"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

const pepper = "muoi-kiem-thu-0123456789"

type fakeIlis struct {
	parcels     []ilis.Parcel
	pageErr     error
	certMissing map[string]bool
	sinceSeen   time.Time
}

func (f *fakeIlis) ListParcels(_ context.Context, size int, token string) (ilis.Page, error) {
	if f.pageErr != nil {
		return ilis.Page{}, f.pageErr
	}
	start := 0
	if token != "" {
		start = 1
	}
	end := min(start+size, len(f.parcels))
	p := ilis.Page{Items: f.parcels[start:end]}
	if end < len(f.parcels) {
		p.NextPageToken = "next"
	}
	return p, nil
}

func (f *fakeIlis) ListChanges(_ context.Context, since time.Time, _ int, _ string) (ilis.Page, error) {
	f.sinceSeen = since
	return ilis.Page{Items: f.parcels, NextCursor: "2026-12-06T08:00:00+07:00"}, f.pageErr
}

func (f *fakeIlis) GetCertificate(_ context.Context, no string) (ilis.CertificateRecord, error) {
	if f.certMissing[no] {
		return ilis.CertificateRecord{}, &ilis.Error{Class: ilis.ClassNotFound, Operation: "get_certificate", HTTPStatus: 404}
	}
	return ilis.CertificateRecord{}, nil
}

type fakePlatform struct {
	parcels map[string]platform.Parcel // khoá: unit|sheet|no
	owners  map[string][]platform.Owner
	units   map[string]platform.AdminUnit
	down    bool
}

func (f *fakePlatform) FindParcels(_ context.Context, unit, sheet, no string) ([]platform.Parcel, error) {
	if f.down {
		return nil, platform.ErrUnavailable
	}
	if p, ok := f.parcels[unit+"|"+sheet+"|"+no]; ok {
		return []platform.Parcel{p}, nil
	}
	return nil, nil
}

func (f *fakePlatform) Owners(_ context.Context, id string) ([]platform.Owner, error) {
	return f.owners[id], nil
}

func (f *fakePlatform) AdminUnit(_ context.Context, code string) (platform.AdminUnit, bool, error) {
	u, ok := f.units[code]
	return u, ok, nil
}

type fakeStore struct {
	job      store.Job
	cursor   string
	result   store.JobResult
	queued   []store.ErrorInput
	enqueued []string
	outbox   []events.Outbox
}

func (s *fakeStore) InsertOutbox(_ context.Context, evs ...events.Outbox) error {
	s.outbox = append(s.outbox, evs...)
	return nil
}

func (s *fakeStore) EnqueueJob(_ context.Context, _, jobType, trigger string) (string, bool, error) {
	s.enqueued = append(s.enqueued, jobType+"/"+trigger)
	return "job", true, nil
}

func (s *fakeStore) ClaimJob(context.Context, string, time.Time) (store.Job, error) {
	if s.job.ID == "" {
		return store.Job{}, store.ErrNoJob
	}
	j := s.job
	s.job = store.Job{}
	return j, nil
}
func (s *fakeStore) LastCursor(context.Context, string) (string, error) { return s.cursor, nil }
func (s *fakeStore) FinishJob(_ context.Context, r store.JobResult) error {
	s.result = r
	return nil
}
func (s *fakeStore) QueueError(_ context.Context, in store.ErrorInput) (store.QueuedError, error) {
	s.queued = append(s.queued, in)
	return store.QueuedError{ID: "e", Occurrences: 1, New: true}, nil
}

func (s *fakeStore) RecoverStale(context.Context, string, time.Time, time.Time) (int, error) {
	return 0, nil
}

func fixture() (*fakeIlis, *fakePlatform) {
	p1 := ilis.Parcel{IlisParcelID: "ILIS-GL-000001", MapSheetNo: "25", ParcelNo: "148", AdminUnitCode: "92TA",
		AreaCentiM2: 12050, TermType: "indefinite", SourceUpdatedAt: time.Date(2026, 11, 20, 1, 0, 0, 0, time.UTC),
		Certificate: &ilis.Certificate{CertificateNo: "GL 000101", Status: "issued", AreaCentiM2: 12050},
		LandUsers:   []ilis.LandUser{{OwnerKind: "citizen", FullName: "Nguyễn Văn A", NationalID: "999000000001"}}}
	p5 := ilis.Parcel{IlisParcelID: "ILIS-GL-000005", MapSheetNo: "18", ParcelNo: "221", LegacyAdminUnitCode: "92L02",
		AreaCentiM2: 15000, TermType: "indefinite", SourceUpdatedAt: time.Date(2026, 12, 2, 1, 0, 0, 0, time.UTC),
		LandUsers: []ilis.LandUser{{OwnerKind: "citizen", FullName: "Đặng Thị H", NationalID: "999000000007"}}}
	il := &fakeIlis{parcels: []ilis.Parcel{p1, p5}, certMissing: map[string]bool{}}
	pl := &fakePlatform{
		parcels: map[string]platform.Parcel{
			"92TA|25|148":  {ID: "11111111-1111-7111-8111-111111111111", IlisParcelID: "ILIS-GL-000001", Certificates: []platform.Certificate{{CertificateNo: "GL 000101", Status: "issued"}}},
			"92L02|18|221": {ID: "55555555-5555-7555-8555-555555555555", IlisParcelID: "ILIS-GL-000005"},
		},
		owners: map[string][]platform.Owner{
			"11111111-1111-7111-8111-111111111111": {{FullName: "Nguyễn Văn A", NationalIDHash: reconcile.HashNationalID("999000000001", pepper)}},
		},
		units: map[string]platform.AdminUnit{"92L02": {Code: "92L02", Successors: []platform.Mapping{{NewUnitCode: "92NK", IsAmbiguous: true}, {NewUnitCode: "92TA", IsAmbiguous: true}}}},
	}
	return il, pl
}

func newSyncer(il IlisAPI, pl platform.Reader, st JobStore) *Syncer {
	return &Syncer{Ilis: il, Platform: pl, Store: st, PageSize: 1, AreaThresholdBP: 50, Pepper: pepper,
		Logger: slog.New(slog.NewTextHandler(io.Discard, nil))}
}

func runJob(t *testing.T, s *Syncer, st *fakeStore, jobType string) store.JobResult {
	t.Helper()
	st.job = store.Job{ID: "job-1", Endpoint: "ilis", JobType: jobType, TriggerKind: TriggerSched}
	ran, res, err := s.RunNext(context.Background())
	if err != nil || !ran {
		t.Fatalf("ran=%v err=%v", ran, err)
	}
	return res
}

func TestFullSyncAddressUnresolved(t *testing.T) {
	il, pl := fixture()
	st := &fakeStore{}
	res := runJob(t, newSyncer(il, pl, st), st, JobFull)
	if res.Status != "partial" || res.RecordsRead != 2 || res.RecordsMatched != 1 || res.RecordsError != 1 {
		t.Fatalf("%+v", res)
	}
	if len(st.queued) != 1 || st.queued[0].Code != "e_addr_unresolved" || st.queued[0].ParcelID != "55555555-5555-7555-8555-555555555555" {
		t.Fatalf("%+v", st.queued)
	}
	if res.CursorTo != "2026-12-02T01:00:00Z" {
		t.Fatal(res.CursorTo)
	}
	if st.queued[0].IlisParcelID != "ILIS-GL-000005" {
		t.Fatalf("lỗi phải ghi mã thửa phía iLIS: %+v", st.queued[0])
	}
	// Ứng viên vào cột admin_unit_candidate_codes (AC-002, T2.C2); thửa chưa giải được địa bàn.
	if c := st.queued[0].AdminUnitCandidateCodes; len(c) != 2 || c[0] != "92NK" || c[1] != "92TA" || st.queued[0].AdminUnitCode != "" {
		t.Fatalf("phạm vi lỗi địa chỉ: %+v", st.queued[0])
	}
	// Chỉ thửa đồng bộ thành công (000001) phát ảnh dữ liệu; thửa có lệch (000005) không phát.
	if len(st.outbox) != 1 || st.outbox[0].EventName != events.IlisParcelSnapshotSynced || st.outbox[0].AggregateID != "ILIS-GL-000001" {
		t.Fatalf("%+v", st.outbox)
	}
}

func TestDriftScenarios(t *testing.T) {
	cases := map[string]struct {
		mutate func(il *fakeIlis, pl *fakePlatform)
		code   string
	}{
		"drift_owner": {func(il *fakeIlis, _ *fakePlatform) { il.parcels[0].LandUsers[0].FullName = "Nguyễn Văn Á" }, "e_mismatch_owner"},
		"drift_area":  {func(il *fakeIlis, _ *fakePlatform) { il.parcels[0].AreaCentiM2 = 12195 }, "e_area_diff"},
		"drift_address": {func(il *fakeIlis, _ *fakePlatform) {
			il.parcels[0].AdminUnitCode, il.parcels[0].LegacyAdminUnitCode = "", "92L02"
		}, "e_addr_unresolved"},
		"cert_not_found": {func(il *fakeIlis, _ *fakePlatform) { il.certMissing["GL 000101"] = true }, "e_cert_not_found"},
	}
	for name, tc := range cases {
		t.Run(name, func(t *testing.T) {
			il, pl := fixture()
			il.parcels = il.parcels[:1]
			tc.mutate(il, pl)
			st := &fakeStore{}
			res := runJob(t, newSyncer(il, pl, st), st, JobFull)
			if len(st.queued) != 1 || st.queued[0].Code != tc.code {
				t.Fatalf("muốn %s, được %+v", tc.code, st.queued)
			}
			if res.RecordsError != 1 || res.RecordsMatched != 0 {
				t.Fatalf("%+v", res)
			}
		})
	}
}

func TestFatalErrorsFailJob(t *testing.T) {
	cases := map[ilis.Class]string{
		ilis.ClassContract:  "contract:",
		ilis.ClassAuth:      "auth:",
		ilis.ClassRateLimit: "rate_limit:",
		ilis.ClassTransport: "transport:",
	}
	for class, prefix := range cases {
		il, pl := fixture()
		il.pageErr = &ilis.Error{Class: class, Operation: "list_parcels", HTTPStatus: 500, Attempts: 6}
		st := &fakeStore{}
		res := runJob(t, newSyncer(il, pl, st), st, JobFull)
		if res.Status != "failed" || !strings.HasPrefix(res.ErrorSummary, prefix) || len(st.queued) != 0 {
			t.Fatalf("%s: %+v", class, res)
		}
	}
}

func TestPlatformUnavailableIsPartialNotQueued(t *testing.T) {
	il, pl := fixture()
	il.parcels = il.parcels[:1]
	pl.down = true
	st := &fakeStore{}
	res := runJob(t, newSyncer(il, pl, st), st, JobFull)
	if res.Status != "partial" || len(st.queued) != 0 || !strings.Contains(res.ErrorSummary, "land-parcel-service") {
		t.Fatalf("%+v", res)
	}
}

func TestDeltaUsesCursor(t *testing.T) {
	il, pl := fixture()
	st := &fakeStore{cursor: "2026-12-01T00:00:00Z"}
	res := runJob(t, newSyncer(il, pl, st), st, JobDelta)
	if !il.sinceSeen.Equal(time.Date(2026, 12, 1, 0, 0, 0, 0, time.UTC)) || res.CursorFrom != "2026-12-01T00:00:00Z" || res.CursorTo != "2026-12-06T08:00:00+07:00" {
		t.Fatalf("%v %+v", il.sinceSeen, res)
	}
	st2 := &fakeStore{}
	runJob(t, newSyncer(il, pl, st2), st2, JobDelta)
	if !il.sinceSeen.Equal(deltaEpoch) {
		t.Fatal("chưa có con trỏ thì đọc từ mốc đầu")
	}
}

func TestEnqueueAndNoJob(t *testing.T) {
	il, pl := fixture()
	st := &fakeStore{}
	s := newSyncer(il, pl, st)
	if _, err := s.Enqueue(context.Background(), JobDelta, TriggerEvent); err != nil || st.enqueued[0] != "ilis_delta/event" {
		t.Fatal(err, st.enqueued)
	}
	if ran, _, err := s.RunNext(context.Background()); ran || err != nil {
		t.Fatal("không có phiên chờ")
	}
}

func TestScheduleRejectsBadSpec(t *testing.T) {
	il, pl := fixture()
	s := newSyncer(il, pl, &fakeStore{})
	if _, err := Schedule(context.Background(), s, "0 2 * * *", "0 */2 * * *"); err != nil {
		t.Fatal(err)
	}
	if _, err := Schedule(context.Background(), s, "không phải cron", "0 */2 * * *"); err == nil {
		t.Fatal("lịch sai phải lỗi")
	}
}
