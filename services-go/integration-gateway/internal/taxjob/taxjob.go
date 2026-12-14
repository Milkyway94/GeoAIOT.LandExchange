// Package taxjob là tác vụ tax_obligation (sync_job_type có sẵn; docs/05 mục 5.6, mục 5.7a): thăm dò các tờ khai
// trong land_parcel.tax_declaration_tracking còn processing và phát tax.notice_received đúng một lần khi cơ quan thuế
// ra thông báo nghĩa vụ tài chính (determined) hoặc từ chối (rejected). Số thuế do cơ quan thuế xác định; gói này
// không tính thuế. Quá số lần thăm dò tối đa thì đánh dấu abandoned, ghi kiểm toán, không tự quyết thay cơ quan thuế.
package taxjob

import (
	"context"
	"fmt"
	"log/slog"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/events"
	"gddd-cantho/services-go/integration-gateway/internal/store"
	"gddd-cantho/services-go/integration-gateway/internal/tax"
)

// Result dựng kết quả để ghi (TaxResult) từ tờ khai cơ quan thuế trả; nil khi tờ khai còn processing.
func Result(ctx context.Context, tr store.TaxTracking, d tax.Declaration, at time.Time) *store.TaxResult {
	n := events.TaxNotice{CaseID: tr.CaseID, CaseCode: tr.CaseCode, DeclarationRef: tr.DeclarationRef,
		DeclarationID: d.ID, Outcome: d.Status, ResultAt: at}
	switch d.Status {
	case tax.StatusDetermined:
		if d.Notice == nil {
			return nil
		}
		no, total, det, due := d.Notice.TaxNoticeNo, d.Notice.TotalVND, d.Notice.DeterminedAt, d.Notice.DueAt
		n.TaxNoticeNo, n.TotalVND, n.DeterminedAt, n.DueAt = &no, &total, &det, &due
		for _, it := range d.Notice.Items {
			n.Items = append(n.Items, events.TaxNoticeItem{FeeType: it.FeeType, PayerRole: it.PayerRole, AmountVND: it.AmountVND,
				BudgetSubItem: it.BudgetSubItem, RateDesc: it.RateDesc, WaiveReason: it.WaiveReason})
		}
	case tax.StatusRejected:
		n.RejectReason = d.RejectReason
	default:
		return nil
	}
	return &store.TaxResult{Status: d.Status, ResultAt: at, TaxNoticeNo: n.TaxNoticeNo,
		Event: func(trackingID string) (events.Outbox, error) {
			n.TrackingID = trackingID
			return events.NewTaxNoticeReceived(ctx, n)
		}}
}

// Store là phần store tác vụ dùng.
type Store interface {
	ClaimDueTaxDeclarations(ctx context.Context, now, next time.Time, limit int) ([]store.TaxTracking, error)
	CompleteTaxDeclaration(ctx context.Context, id string, res store.TaxResult) (bool, error)
	AbandonTaxDeclaration(ctx context.Context, id string, at time.Time, evs ...events.Outbox) (bool, error)
}

// TaxReader đọc tờ khai ở cơ quan thuế (tax.Client).
type TaxReader interface {
	GetDeclaration(ctx context.Context, id string) (tax.Declaration, error)
}

// Poller chạy định kỳ.
type Poller struct {
	Store Store
	Tax   TaxReader
	// Interval là khoảng giữa hai lần thăm dò một tờ khai; MaxPolls là số lần tối đa; BatchSize là số tờ khai mỗi lượt.
	// CẦN CHỐT: CC-17 — tài liệu chưa có giá trị (land_parcel V013: cấu hình của integration-gateway).
	Interval  time.Duration
	MaxPolls  int
	BatchSize int
	Logger    *slog.Logger
	Now       func() time.Time
}

func (p *Poller) now() time.Time {
	if p.Now != nil {
		return p.Now()
	}
	return time.Now()
}

// RunOnce thăm dò các tờ khai đến hạn; trả số tờ khai đã có kết quả. Lỗi gọi cơ quan thuế không làm dừng lượt: tờ
// khai đó chờ lần thăm dò sau (next_poll_at đã dời).
func (p *Poller) RunOnce(ctx context.Context) (int, error) {
	now := p.now()
	due, err := p.Store.ClaimDueTaxDeclarations(ctx, now, now.Add(p.Interval), p.BatchSize)
	if err != nil {
		return 0, err
	}
	done := 0
	for _, tr := range due {
		ok, err := p.poll(ctx, tr)
		if err != nil {
			p.Logger.WarnContext(ctx, "thăm dò tờ khai thuế lỗi, chờ lượt sau", slog.String("tracking_id", tr.ID), slog.Any("err", err))
			continue
		}
		if ok {
			done++
		}
	}
	return done, nil
}

func (p *Poller) poll(ctx context.Context, tr store.TaxTracking) (bool, error) {
	if tr.DeclarationID == "" {
		return false, p.abandonIfExhausted(ctx, tr)
	}
	d, err := p.Tax.GetDeclaration(connector.WithCaseCode(ctx, tr.CaseCode), tr.DeclarationID)
	if err != nil {
		if aerr := p.abandonIfExhausted(ctx, tr); aerr != nil {
			return false, aerr
		}
		return false, fmt.Errorf("đọc tờ khai %s: %w", tr.DeclarationID, err)
	}
	res := Result(ctx, tr, d, p.now())
	if res == nil {
		return false, p.abandonIfExhausted(ctx, tr)
	}
	return p.Store.CompleteTaxDeclaration(ctx, tr.ID, *res)
}

// abandonIfExhausted đánh dấu abandoned khi đã thăm dò đủ MaxPolls lần (poll_count đã tăng khi nhận).
func (p *Poller) abandonIfExhausted(ctx context.Context, tr store.TaxTracking) error {
	if p.MaxPolls <= 0 || tr.PollCount < p.MaxPolls {
		return nil
	}
	at := p.now()
	audit, err := events.NewAuditEntry(ctx, events.Audit{ActionCode: "tax_declaration.abandon",
		ActionLabel: "Ngừng thăm dò tờ khai thuế vì quá số lần tối đa, chờ cán bộ liên hệ cơ quan thuế",
		TargetType:  "tax_declaration_tracking", TargetID: tr.ID, TargetLabel: tr.CaseCode, Result: "needs_review",
		Details: map[string]any{"declaration_ref": tr.DeclarationRef, "poll_count": tr.PollCount}}, at)
	if err != nil {
		return err
	}
	ok, err := p.Store.AbandonTaxDeclaration(ctx, tr.ID, at, audit)
	if err == nil && ok {
		p.Logger.WarnContext(ctx, "ngừng thăm dò tờ khai thuế", slog.String("tracking_id", tr.ID), slog.Int("poll_count", tr.PollCount))
	}
	return err
}

// Run chạy đến khi ctx huỷ, mỗi tick một lượt.
func (p *Poller) Run(ctx context.Context, tick time.Duration) error {
	t := time.NewTicker(tick)
	defer t.Stop()
	for {
		if _, err := p.RunOnce(ctx); err != nil && ctx.Err() == nil {
			p.Logger.ErrorContext(ctx, "tác vụ tax_obligation lỗi", slog.Any("err", err))
		}
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}
