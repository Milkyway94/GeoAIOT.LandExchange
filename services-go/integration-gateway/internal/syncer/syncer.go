// Package syncer chạy phiên đồng bộ iLIS theo lô (ilis_full, ilis_delta) và theo sự kiện
// (webhook iLIS, trigger_kind = 'event'), so khớp với bản sao của sàn và đưa lệch dữ liệu vào
// hàng đợi lỗi đồng bộ (docs/05 mục 5.2, 5.9–5.11).
//
// Không ghi đè, không tự hoà giải: phát hiện lệch chỉ sinh bản ghi sync_error_queue cùng sự kiện
// sync.error_queued (để land-parcel-service tạm khoá giao dịch thửa) trong cùng giao dịch.
package syncer

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"gddd-cantho/libs/go/requestid"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/platform"
	"gddd-cantho/services-go/integration-gateway/internal/reconcile"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// Loại phiên (enum sync_job_type) và cách kích hoạt (chk_sync_trigger_kind).
const (
	JobFull       = "ilis_full"
	JobDelta      = "ilis_delta"
	TriggerSched  = "schedule"
	TriggerEvent  = "event"
	statusOK      = "succeeded"
	statusPartial = "partial"
	statusFailed  = "failed"
)

// deltaEpoch là mốc since khi chưa có phiên thành công nào: đọc mọi bản ghi có biến động.
var deltaEpoch = time.Date(1970, 1, 1, 0, 0, 0, 0, time.UTC)

// IlisAPI là phần adapter iLIS mà đồng bộ dùng.
type IlisAPI interface {
	ListParcels(ctx context.Context, pageSize int, pageToken string) (ilis.Page, error)
	ListChanges(ctx context.Context, since time.Time, pageSize int, pageToken string) (ilis.Page, error)
	GetCertificate(ctx context.Context, certificateNo string) (ilis.CertificateRecord, error)
}

// JobStore là phần store mà đồng bộ dùng.
type JobStore interface {
	EnqueueJob(ctx context.Context, endpoint, jobType, trigger string) (string, bool, error)
	ClaimJob(ctx context.Context, endpoint string, now time.Time) (store.Job, error)
	LastCursor(ctx context.Context, endpoint string) (string, error)
	FinishJob(ctx context.Context, r store.JobResult) error
	QueueError(ctx context.Context, in store.ErrorInput) (store.QueuedError, error)
	RecoverStale(ctx context.Context, endpoint string, startedBefore, now time.Time) (int, error)
	// InsertOutbox ghi sự kiện vào hộp thư ra (ilis.parcel_snapshot_synced).
	InsertOutbox(ctx context.Context, evs ...events.Outbox) error
}

// Syncer điều phối phiên đồng bộ.
type Syncer struct {
	Ilis            IlisAPI
	Platform        platform.Reader
	Store           JobStore
	PageSize        int
	AreaThresholdBP int64
	Pepper          string
	// StaleAfter: phiên running quá thời lượng này coi là bị gián đoạn và chuyển failed.
	StaleAfter time.Duration
	Logger     *slog.Logger
	Now        func() time.Time
}

func (s *Syncer) now() time.Time {
	if s.Now != nil {
		return s.Now()
	}
	return time.Now()
}

// Enqueue tạo phiên chờ chạy.
func (s *Syncer) Enqueue(ctx context.Context, jobType, trigger string) (string, error) {
	id, created, err := s.Store.EnqueueJob(ctx, ilis.EndpointCode, jobType, trigger)
	if err != nil {
		return "", err
	}
	s.Logger.InfoContext(ctx, "xếp phiên đồng bộ", slog.String("sync_job_id", id),
		slog.String("job_type", jobType), slog.String("trigger_kind", trigger), slog.Bool("created", created))
	return id, nil
}

// RunNext nhận và chạy một phiên đang chờ. Trả false khi không có phiên nào.
func (s *Syncer) RunNext(ctx context.Context) (bool, store.JobResult, error) {
	job, err := s.Store.ClaimJob(ctx, ilis.EndpointCode, s.now())
	if errors.Is(err, store.ErrNoJob) {
		return false, store.JobResult{}, nil
	}
	if err != nil {
		return false, store.JobResult{}, err
	}
	res := s.run(ctx, job)
	if err := s.Store.FinishJob(context.WithoutCancel(ctx), res); err != nil {
		return true, res, fmt.Errorf("ghi kết quả phiên %s: %w", job.ID, err)
	}
	s.Logger.InfoContext(ctx, "kết thúc phiên đồng bộ", slog.String("sync_job_id", job.ID),
		slog.String("status", res.Status), slog.Int("records_read", res.RecordsRead),
		slog.Int("records_matched", res.RecordsMatched), slog.Int("records_error", res.RecordsError))
	return true, res, nil
}

// Work chạy vòng nhận phiên đến khi ctx huỷ.
func (s *Syncer) Work(ctx context.Context, interval time.Duration) {
	t := time.NewTicker(interval)
	defer t.Stop()
	for {
		s.recoverStale(ctx)
		for {
			ran, _, err := s.RunNext(ctx)
			if err != nil {
				s.Logger.ErrorContext(ctx, "chạy phiên đồng bộ lỗi", slog.Any("err", err))
				break
			}
			if !ran || ctx.Err() != nil {
				break
			}
		}
		select {
		case <-ctx.Done():
			return
		case <-t.C:
		}
	}
}

func (s *Syncer) recoverStale(ctx context.Context) {
	if s.StaleAfter <= 0 {
		return
	}
	now := s.now()
	n, err := s.Store.RecoverStale(ctx, ilis.EndpointCode, now.Add(-s.StaleAfter), now)
	if err != nil {
		s.Logger.ErrorContext(ctx, "thu hồi phiên treo lỗi", slog.Any("err", err))
		return
	}
	if n > 0 {
		s.Logger.WarnContext(ctx, "đã chuyển phiên treo sang failed", slog.Int("count", n))
	}
}

// run chạy một phiên; mọi lỗi được chuyển thành kết quả phiên.
func (s *Syncer) run(ctx context.Context, job store.Job) store.JobResult {
	ctx = requestid.With(ilis.WithSyncJob(ctx, job.ID), requestid.New())
	res := store.JobResult{Job: job}
	var since time.Time
	if job.JobType == JobDelta {
		since = deltaEpoch
		cur, err := s.Store.LastCursor(ctx, ilis.EndpointCode)
		if err != nil {
			return s.fail(res, "Không đọc được con trỏ đồng bộ của phiên trước")
		}
		if cur != "" {
			t, perr := time.Parse(time.RFC3339, cur)
			if perr != nil {
				return s.fail(res, "Con trỏ đồng bộ của phiên trước không hợp lệ")
			}
			since = t
		}
		res.CursorFrom = since.Format(time.RFC3339)
	}
	var maxUpdated time.Time
	techErrors := 0
	token := ""
	for {
		var page ilis.Page
		var err error
		if job.JobType == JobDelta {
			page, err = s.Ilis.ListChanges(ctx, since, s.PageSize, token)
		} else {
			page, err = s.Ilis.ListParcels(ctx, s.PageSize, token)
		}
		if err != nil {
			return s.fail(res, summarize(err))
		}
		for _, p := range page.Items {
			res.RecordsRead++
			if p.SourceUpdatedAt.After(maxUpdated) {
				maxUpdated = p.SourceUpdatedAt
			}
			matched, conflict, err := s.processParcel(ctx, job, p)
			switch {
			case err != nil && errors.Is(err, platform.ErrUnavailable):
				techErrors++
			case err != nil:
				return s.fail(res, summarize(err))
			}
			if matched {
				res.RecordsMatched++
			}
			if conflict {
				res.RecordsError++
			}
		}
		if job.JobType == JobDelta && page.NextCursor != "" {
			res.CursorTo = page.NextCursor
		}
		if page.NextPageToken == "" {
			break
		}
		token = page.NextPageToken
	}
	if job.JobType == JobFull && !maxUpdated.IsZero() {
		res.CursorTo = maxUpdated.Format(time.RFC3339)
	}
	if job.JobType == JobDelta && res.CursorTo == "" {
		res.CursorTo = res.CursorFrom
	}
	res.Status = statusOK
	if res.RecordsError > 0 || techErrors > 0 {
		res.Status = statusPartial
	}
	if techErrors > 0 {
		res.ErrorSummary = fmt.Sprintf("Không đối chiếu được %d bản ghi vì land-parcel-service không khả dụng", techErrors)
	}
	res.FinishedAt = s.now()
	return res
}

func (s *Syncer) fail(res store.JobResult, summary string) store.JobResult {
	res.Status = statusFailed
	res.ErrorSummary = summary
	res.FinishedAt = s.now()
	return res
}

// summarize tóm tắt lỗi cho sync_job.error_summary theo nhóm docs/05 mục 5.9, không chứa dữ
// liệu cá nhân hay nội dung phản hồi.
func summarize(err error) string {
	e, ok := ilis.AsError(err)
	if !ok {
		return "Lỗi nội bộ khi đồng bộ"
	}
	status := ""
	if e.HTTPStatus != 0 {
		status = fmt.Sprintf(", HTTP %d", e.HTTPStatus)
	}
	switch e.Class {
	case ilis.ClassAuth:
		return fmt.Sprintf("auth: iLIS từ chối xác thực (%s%s); không thử lại", e.Operation, status)
	case ilis.ClassContract:
		return fmt.Sprintf("contract: phản hồi iLIS sai lược đồ (%s%s); dừng phiên để tránh ghi sai hàng loạt", e.Operation, status)
	case ilis.ClassRateLimit:
		return fmt.Sprintf("rate_limit: iLIS giới hạn tần suất (%s%s) sau %d lần gọi; hoãn sang chu kỳ đồng bộ sau", e.Operation, status, e.Attempts)
	case ilis.ClassNotFound:
		return fmt.Sprintf("contract: iLIS trả không tìm thấy cho thao tác theo lô (%s)", e.Operation)
	default:
		if e.CircuitOpen {
			return fmt.Sprintf("transport: bộ ngắt mạch đang mở (%s)", e.Operation)
		}
		return fmt.Sprintf("transport: iLIS không phản hồi (%s%s) sau %d lần gọi", e.Operation, status, e.Attempts)
	}
}

// processParcel so khớp một thửa. Trả matched (sàn có thửa và không lệch), conflict (đã đưa
// ít nhất một lệch vào hàng đợi).
func (s *Syncer) processParcel(ctx context.Context, job store.Job, p ilis.Parcel) (matched, conflict bool, err error) {
	var legacy *platform.AdminUnit
	if p.AdminUnitCode == "" && p.LegacyAdminUnitCode != "" {
		u, found, err := s.Platform.AdminUnit(ctx, p.LegacyAdminUnitCode)
		if err != nil {
			return false, false, err
		}
		if found {
			legacy = &u
		}
	}
	addr := reconcile.ResolveAddress(p, legacy)
	plat, err := s.findPlatform(ctx, p, addr.LookupCode)
	if err != nil {
		return false, false, err
	}
	var findings []*reconcile.Finding
	if addr.Finding != nil {
		findings = append(findings, addr.Finding)
	}
	if f := reconcile.AreaDiff(p, plat, s.AreaThresholdBP); f != nil {
		findings = append(findings, f)
	}
	if plat != nil {
		owners, err := s.Platform.Owners(ctx, plat.ID)
		if err != nil {
			return false, false, err
		}
		if f := reconcile.OwnerMismatch(p.LandUsers, owners, s.Pepper); f != nil {
			findings = append(findings, f)
		}
		var missing []string
		for _, no := range reconcile.ActiveCertificates(plat) {
			if _, err := s.Ilis.GetCertificate(ctx, no); err != nil {
				if ilis.IsNotFound(err) {
					missing = append(missing, no)
					continue
				}
				return false, false, err
			}
		}
		if f := reconcile.CertificateNotFound(p, missing); f != nil {
			findings = append(findings, f)
		}
	}
	parcelID, scopeCode := "", addr.AdminUnitCode
	if plat != nil {
		parcelID = plat.ID
		if plat.AdminUnitCode != "" {
			scopeCode = plat.AdminUnitCode // AC-001: theo nơi có thửa đất trên bản sao của sàn
		}
	}
	for _, f := range findings {
		q, err := s.Store.QueueError(ctx, store.ErrorInput{
			Endpoint: ilis.EndpointCode, JobID: job.ID, Code: f.Code, Message: f.Message,
			ParcelID: parcelID, IlisParcelID: p.IlisParcelID, AdminUnitCode: scopeCode,
			AdminUnitCandidateCodes: f.Candidates, TargetLabel: p.IlisParcelID,
			PlatformValue: f.PlatformValue, ExternalValue: f.ExternalValue, At: s.now(),
		})
		if err != nil {
			return false, false, fmt.Errorf("ghi hàng đợi lỗi: %w", err)
		}
		s.Logger.InfoContext(ctx, "lệch dữ liệu với iLIS", slog.String("error_code", f.Code),
			slog.String("ilis_parcel_id", p.IlisParcelID), slog.String("parcel_id", parcelID),
			slog.String("sync_error_id", q.ID), slog.Bool("new", q.New), slog.Bool("kept_closed_decision", q.Skipped))
	}
	if len(findings) == 0 {
		if err := s.publishSnapshot(ctx, job, p, addr.AdminUnitCode, parcelID); err != nil {
			return false, false, err
		}
	}
	return plat != nil && len(findings) == 0, len(findings) > 0, nil
}

// publishSnapshot phát ilis.parcel_snapshot_synced qua hộp thư ra cho thửa đồng bộ thành công
// (không có lệch). Thửa có lệch không phát: land-parcel-service áp ảnh mới sẽ là tự hoà giải,
// trong khi lệch phải chờ cán bộ xác minh (docs/05 mục 5.11 nguyên tắc 2).
func (s *Syncer) publishSnapshot(ctx context.Context, job store.Job, p ilis.Parcel, adminUnitCode, parcelID string) error {
	now := s.now()
	ev, err := events.NewIlisParcelSnapshotSynced(ctx, BuildSnapshot(p, adminUnitCode, parcelID, job.ID, s.Pepper, now), now)
	if err != nil {
		return err
	}
	if err := s.Store.InsertOutbox(ctx, ev); err != nil {
		return fmt.Errorf("ghi ilis.parcel_snapshot_synced: %w", err)
	}
	return nil
}

// findPlatform tìm bản sao của thửa trên sàn. Nhiều kết quả (đơn vị cũ tách nhiều nơi) thì chỉ
// nhận thửa cùng ilis_parcel_id, không tự lấy phần tử đầu.
func (s *Syncer) findPlatform(ctx context.Context, p ilis.Parcel, lookupCode string) (*platform.Parcel, error) {
	if lookupCode == "" {
		return nil, nil
	}
	list, err := s.Platform.FindParcels(ctx, lookupCode, p.MapSheetNo, p.ParcelNo)
	if err != nil {
		return nil, err
	}
	for i := range list {
		if list[i].IlisParcelID == p.IlisParcelID {
			return &list[i], nil
		}
	}
	if len(list) == 1 && list[0].IlisParcelID == "" {
		return &list[0], nil
	}
	return nil, nil
}
