// Package anchoring chạy ba việc nền của sổ cái:
//
//   - gom lô: mỗi chu kỳ anchor_batch_interval_seconds (CẦN CHỐT: D-06), gom mắt chuỗi chưa thuộc
//     lô nào thành cây Merkle, tạo một lô trên mọi lớp đang ghi (primary, secondary, archive);
//   - gửi: mỗi lớp một vòng riêng, đưa từng lô chưa xác nhận tới hiện thực Adapter của lớp đó, theo
//     thứ tự tạo; lỗi tạm thời hay lớp chưa hiện thực/chưa cấu hình thì giữ pending và thử lại không
//     giới hạn với giãn cách tăng dần; chỉ sai lệch toàn vẹn (ledger.ErrIntegrity) hoặc hợp đồng từ
//     chối (ledger.ErrRejected) mới thành failed và phát audit.anchor_failed, vẫn kiểm lại về sau;
//   - đóng dấu thời gian mức lô: merkle_root của mỗi lô chưa có dấu được gửi tới TSA (RFC 3161),
//     token đã kiểm ghi vào blockchain_anchor.tsa_token, tsa_authority, tsa_timestamp (docs/09 mục 9.6
//     "Định dạng cây Merkle và bằng chứng"); TSA không khả dụng thì lô vẫn gửi lên sổ cái, dấu thời
//     gian đóng bổ sung ở lượt sau. Riêng lớp local_hash_chain, lô chỉ được xác nhận khi đã có dấu
//     mức lô: mắt chuỗi ghi lúc TSA ngừng không có dấu riêng, dấu lô là bằng chứng thời gian của nó
//     (docs/05 mục 5.17, docs/04 mục 3.13a, task T2.C11, CC-193); lô chưa có dấu nằm pending;
//   - đối chiếu: lô secondary đã xác nhận được đối chiếu với lô primary cùng nhóm (cross_check_status);
//   - gán mã xác minh bù (QT-VC9): mã thường được gán ngay trong giao dịch xác nhận lô primary; tác vụ
//     này gán cho bản ghi nào của lô primary confirmed còn thiếu mã. Idempotent, an toàn khi nhiều bản
//     sao chạy cùng lúc (mỗi bản ghi tối đa một mã, ràng buộc uq_vc_record).
//
// Không có nhánh nào đánh dấu "đã ghi mốc" khi lớp sổ cái chưa xác nhận (CLAUDE.md ràng buộc 6).
package anchoring

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"log/slog"
	"sync"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

// Store là phần store mà worker dùng.
type Store interface {
	BuildBatch(ctx context.Context, maxRecords int, layers []ledger.Layer) (int, error)
	UnconfirmedAnchors(ctx context.Context, network ledger.Network, limit int) ([]store.Anchor, error)
	PendingCrossChecks(ctx context.Context, limit int) ([]store.Anchor, error)
	GroupPrimary(ctx context.Context, groupID string) (store.Anchor, error)
	BatchOf(ctx context.Context, a store.Anchor) (ledger.Batch, error)
	MarkReceipt(ctx context.Context, a store.Anchor, r ledger.Receipt, now time.Time) error
	MarkFailure(ctx context.Context, a store.Anchor, cause error, permanent bool, now time.Time) error
	MarkCrossCheck(ctx context.Context, anchorID string, result ledger.CrossCheck, note string, now time.Time) error
	UnstampedGroups(ctx context.Context, limit int) ([]store.GroupRoot, error)
	StampGroup(ctx context.Context, g store.GroupRoot, st tsa.Stamp) (int, error)
	AnchorsMissingCodes(ctx context.Context, limit int) ([]string, error)
	AssignVerificationCodes(ctx context.Context, anchorID string) (int, error)
}

// Locker là khoá chọn một bản sao (store.SessionLock).
type Locker interface {
	Hold(ctx context.Context) (bool, error)
}

// pageSize là số lô xử lý mỗi lượt cho một lớp.
const pageSize = 100

// Worker chạy gom lô, gửi và đối chiếu.
type Worker struct {
	Store    Store
	Registry *ledger.Registry
	// TSA đóng dấu thời gian mức lô.
	TSA           tsa.Stamper
	Layers        []ledger.Layer
	BatchInterval time.Duration
	MaxRecords    int
	PollInterval  time.Duration
	// Backoff trả giãn cách trước lần thử thứ n (n >= 1), không giới hạn n.
	Backoff func(attempt int) time.Duration
	Logger  *slog.Logger
	Now     func() time.Time
	// Exclusive là khoá chọn một bản sao chạy vòng gửi của một lớp chuỗi khối (task T5.5, khoá tư vấn
	// PostgreSQL pg_try_advisory_lock): một khoá ký, một tiến trình gửi (docs/runbooks/khoa-ghi-moc.md mục
	// 1). Bản sao không giữ khoá bỏ qua vòng gửi lớp đó; lớp không có khoá (lớp 1) luôn chạy ở mọi bản sao.
	Exclusive map[ledger.Network]Locker
	// Ready là điều kiện trước khi gửi của một lớp (kiểm hợp đồng Besu đang cấu hình, task T5.5). Lỗi thì
	// lô của lớp đó nằm chờ ở lượt này; không bao giờ đánh dấu đã ghi.
	Ready map[ledger.Network]func(context.Context) error

	stampMu sync.Mutex
}

func (w *Worker) now() time.Time {
	if w.Now != nil {
		return w.Now()
	}
	return time.Now()
}

// BuildOnce gom toàn bộ hàng chờ hiện có thành các lô tối đa MaxRecords bản ghi.
func (w *Worker) BuildOnce(ctx context.Context) (int, error) {
	total := 0
	for {
		n, err := w.Store.BuildBatch(ctx, w.MaxRecords, w.Layers)
		total += n
		if err != nil || n < w.MaxRecords {
			return total, err
		}
	}
}

// due cho biết lô đã đến lượt thử (lần đầu thì ngay).
func (w *Worker) due(a store.Anchor, now time.Time) bool {
	if a.RetryCount == 0 || w.Backoff == nil {
		return true
	}
	return !now.Before(a.UpdatedAt.Add(w.Backoff(a.RetryCount)))
}

// SubmitOnce gửi các lô chưa xác nhận của mọi lớp đang ghi. Trên mỗi lớp, gặp lỗi tạm thời thì
// dừng lớp đó ở lượt này để giữ thứ tự thời gian quyết định.
func (w *Worker) SubmitOnce(ctx context.Context) error {
	var errs []error
	for _, layer := range w.Layers {
		if err := w.submitLayer(ctx, layer.Network); err != nil {
			errs = append(errs, err)
		}
	}
	return errors.Join(errs...)
}

func (w *Worker) submitLayer(ctx context.Context, network ledger.Network) error {
	adapter, err := w.Registry.For(network)
	if err != nil {
		return err
	}
	anchors, err := w.Store.UnconfirmedAnchors(ctx, network, pageSize)
	if err != nil {
		return err
	}
	for _, a := range anchors {
		now := w.now()
		if !w.due(a, now) {
			return nil // giữ thứ tự: lô sau không vượt lô trước đang chờ giãn cách
		}
		if network == ledger.NetworkLocalHashChain && !a.Stamped {
			// Chưa có dấu mức lô (TSA ngừng): lô nằm pending, không xác nhận, không mã xác minh. Giữ thứ
			// tự: lô sau không vượt lô này. Không tính là lần gửi lỗi, không tăng retry_count.
			return nil
		}
		batch, err := w.Store.BatchOf(ctx, a)
		if err != nil {
			return err
		}
		rc, serr := adapter.Submit(ctx, batch)
		if serr == nil {
			if err := w.Store.MarkReceipt(ctx, a, rc, now); err != nil {
				return err
			}
			continue
		}
		// Lớp chưa hiện thực hay không khả dụng: lô nằm chờ ở trạng thái hiện tại (pending), không
		// thành failed (ràng buộc 6). Chỉ sai lệch toàn vẹn và hợp đồng từ chối (revert, quy tắc
		// besu_retry) mới chuyển failed và phát audit.anchor_failed làm cảnh báo; lô vẫn được kiểm lại
		// theo giãn cách, không bao giờ bị bỏ.
		permanent := errors.Is(serr, ledger.ErrIntegrity) || errors.Is(serr, ledger.ErrRejected)
		lvl := slog.LevelWarn
		if permanent {
			lvl = slog.LevelError
		}
		w.Logger.Log(ctx, lvl, "ghi mốc chưa thành công, lô nằm chờ",
			slog.String("anchor_id", a.ID), slog.String("network", string(network)),
			slog.Int("retry_count", a.RetryCount), slog.String("error", serr.Error()))
		if err := w.Store.MarkFailure(ctx, a, serr, permanent, now); err != nil {
			return err
		}
		return nil
	}
	return nil
}

// StampOnce đóng dấu thời gian mức lô cho các lô chưa có dấu, lô cũ trước. TSA lỗi thì dừng lượt
// này (lô còn lại đóng dấu ở lượt sau); không lô nào bị bỏ. Trả số lô đã đóng dấu.
func (w *Worker) StampOnce(ctx context.Context) (int, error) {
	w.stampMu.Lock() // vòng gom lô và vòng gửi lớp 1 cùng đóng dấu: không gọi TSA hai lần cho một lô
	defer w.stampMu.Unlock()
	if w.TSA == nil {
		return 0, errors.New("worker thiếu TSA: dấu thời gian mức lô là bắt buộc")
	}
	groups, err := w.Store.UnstampedGroups(ctx, pageSize)
	if err != nil {
		return 0, err
	}
	done := 0
	for _, g := range groups {
		st, err := w.TSA.Stamp(ctx, g.MerkleRoot)
		if err != nil {
			return done, fmt.Errorf("đóng dấu thời gian lô %s: %w", g.GroupID, err)
		}
		if _, err := w.Store.StampGroup(ctx, g, st); err != nil {
			return done, err
		}
		done++
	}
	return done, nil
}

// CrossCheckOnce đối chiếu lô secondary đã xác nhận với lô primary cùng nhóm: merkle_root phải
// bằng nhau và lớp secondary phải xác minh được lô. Lệch là sự cố toàn vẹn, không tự hoà giải.
func (w *Worker) CrossCheckOnce(ctx context.Context) error {
	anchors, err := w.Store.PendingCrossChecks(ctx, pageSize)
	if err != nil {
		return err
	}
	for _, a := range anchors {
		primary, err := w.Store.GroupPrimary(ctx, a.GroupID)
		if err != nil {
			return err
		}
		if primary.Status != ledger.StatusConfirmed {
			continue
		}
		now := w.now()
		if !bytes.Equal(primary.MerkleRoot, a.MerkleRoot) {
			if err := w.Store.MarkCrossCheck(ctx, a.ID, ledger.CrossMismatched, "merkle_root khác lô primary", now); err != nil {
				return err
			}
			continue
		}
		adapter, err := w.Registry.For(a.Network)
		if err != nil {
			return err
		}
		batch, err := w.Store.BatchOf(ctx, a)
		if err != nil {
			return err
		}
		verr := adapter.Verify(ctx, batch)
		switch {
		case verr == nil:
			err = w.Store.MarkCrossCheck(ctx, a.ID, ledger.CrossMatched, "", now)
		case errors.Is(verr, ledger.ErrIntegrity):
			w.Logger.ErrorContext(ctx, "đối chiếu hai lớp sổ cái lệch", slog.String("anchor_id", a.ID))
			err = w.Store.MarkCrossCheck(ctx, a.ID, ledger.CrossMismatched, verr.Error(), now)
		default:
			continue // lỗi tạm thời: giữ pending, đối chiếu lại lượt sau
		}
		if err != nil {
			return err
		}
	}
	return nil
}

// AssignCodesOnce gán mã xác minh cho bản ghi còn thiếu mã của các lô primary đã confirmed. Trả số
// mã đã gán. Lô chưa confirmed không bao giờ được gán (store và trigger trg_vc_guard cùng chặn).
func (w *Worker) AssignCodesOnce(ctx context.Context) (int, error) {
	ids, err := w.Store.AnchorsMissingCodes(ctx, pageSize)
	if err != nil {
		return 0, err
	}
	total := 0
	for _, id := range ids {
		n, err := w.Store.AssignVerificationCodes(ctx, id)
		total += n
		if err != nil {
			return total, fmt.Errorf("gán mã xác minh cho lô %s: %w", id, err)
		}
	}
	return total, nil
}

func (w *Worker) assignCodes(ctx context.Context) {
	if n, err := w.AssignCodesOnce(ctx); err != nil && ctx.Err() == nil {
		w.Logger.ErrorContext(ctx, "gán mã xác minh bù lỗi, sẽ thử lại", slog.String("error", err.Error()))
	} else if n > 0 {
		w.Logger.InfoContext(ctx, "đã gán mã xác minh bù", slog.Int("codes", n))
	}
}

// Run chạy đến khi ctx huỷ. Mỗi lớp đang ghi có vòng gửi riêng: lớp secondary (Besu) chậm hay không
// khả dụng không làm chậm việc xác nhận lô primary và gán mã xác minh (docs/09 mục 9.6 điểm 3a).
func (w *Worker) Run(ctx context.Context) error {
	batchTick := time.NewTicker(w.BatchInterval)
	defer batchTick.Stop()
	pollTick := time.NewTicker(w.PollInterval)
	defer pollTick.Stop()
	var wg sync.WaitGroup
	defer wg.Wait()
	for _, l := range w.Layers {
		wg.Add(1)
		go func(n ledger.Network) {
			defer wg.Done()
			w.runLayer(ctx, n)
		}(l.Network)
	}
	w.assignCodes(ctx) // bù cho lô đã xác nhận trước khi có bảng mã hoặc trước lần khởi động lại
	for {
		select {
		case <-ctx.Done():
			return nil
		case <-batchTick.C:
			if n, err := w.BuildOnce(ctx); err != nil && ctx.Err() == nil {
				w.Logger.ErrorContext(ctx, "gom lô ghi mốc lỗi", slog.String("error", err.Error()))
			} else if n > 0 {
				w.Logger.InfoContext(ctx, "đã gom lô ghi mốc", slog.Int("records", n))
			}
			w.stamp(ctx)
			w.assignCodes(ctx)
		case <-pollTick.C:
			if err := w.CrossCheckOnce(ctx); err != nil && ctx.Err() == nil {
				w.Logger.ErrorContext(ctx, "đối chiếu lô ghi mốc lỗi", slog.String("error", err.Error()))
			}
		}
	}
}

// mayRun cho biết bản sao này chạy vòng gửi của lớp n ở lượt này: giữ khoá chọn một bản sao (nếu lớp có
// khoá) và điều kiện trước khi gửi đạt. leader giữ trạng thái lượt trước để chỉ ghi nhật ký khi đổi.
func (w *Worker) mayRun(ctx context.Context, n ledger.Network, leader *bool) bool {
	if l, ok := w.Exclusive[n]; ok && l != nil {
		held, err := l.Hold(ctx)
		if err != nil {
			if ctx.Err() == nil {
				w.Logger.WarnContext(ctx, "không kiểm được khoá vòng gửi, bỏ lượt này", slog.String("network", string(n)),
					slog.String("error", err.Error()))
			}
			held = false
		}
		if held != *leader {
			*leader = held
			w.Logger.InfoContext(ctx, "vòng gửi lớp chuỗi khối", slog.String("network", string(n)), slog.Bool("ban_sao_nay_gui", held))
		}
		if !held {
			return false
		}
	}
	if ready, ok := w.Ready[n]; ok && ready != nil {
		if err := ready(ctx); err != nil {
			return false
		}
	}
	return true
}

// runLayer là vòng gửi của một lớp.
func (w *Worker) runLayer(ctx context.Context, n ledger.Network) {
	tick := time.NewTicker(w.PollInterval)
	defer tick.Stop()
	leader := false
	for {
		select {
		case <-ctx.Done():
			return
		case <-tick.C:
			if !w.mayRun(ctx, n, &leader) {
				continue
			}
			if n == ledger.NetworkLocalHashChain {
				w.stamp(ctx) // đóng dấu trước khi gửi: lô local_hash_chain cần dấu mức lô mới được xác nhận
			}
			if err := w.submitLayer(ctx, n); err != nil && ctx.Err() == nil {
				w.Logger.ErrorContext(ctx, "gửi lô ghi mốc lỗi", slog.String("network", string(n)),
					slog.String("error", err.Error()))
			}
		}
	}
}

func (w *Worker) stamp(ctx context.Context) {
	if _, err := w.StampOnce(ctx); err != nil && ctx.Err() == nil {
		w.Logger.WarnContext(ctx, "chưa đóng được dấu thời gian mức lô, sẽ thử lại", slog.String("error", err.Error()))
	}
}
