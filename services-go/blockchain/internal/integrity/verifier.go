// Package integrity là tác vụ định kỳ kiểm toàn vẹn toàn chuỗi transaction_hash_chain (docs/09 mục
// 9.5 "Chống sửa" lớp 2, mục 9.6 lớp 1): duyệt mọi mắt theo seq, tính lại chain_hash, kiểm mỗi mắt
// nối vào mắt liền trước, kiểm dấu thời gian TSA đã lưu của từng mắt và của từng lô (merkle_root,
// blockchain_anchor.tsa_token, task T2.3b). Kết quả KHÔNG ghi lại vào bảng chuỗi (bảng
// bất biến) mà ghi vào nhật ký giám sát.
package integrity

import (
	"context"
	"crypto/x509"
	"errors"
	"log/slog"
	"time"

	"gddd-cantho/services-go/blockchain/internal/chain"
	"gddd-cantho/services-go/blockchain/internal/store"
	"gddd-cantho/services-go/blockchain/internal/tsa"
)

// Walker là phần store mà tác vụ dùng.
type Walker interface {
	WalkChain(ctx context.Context, pageSize int, fn func(l chain.Link, prev []byte, stamp store.StoredStamp) error) (int, error)
	WalkAnchorStamps(ctx context.Context, pageSize int, fn func(store.AnchorStamp) error) (int, error)
}

// Report là kết quả một lượt kiểm.
type Report struct {
	Links int
	// Break là chỗ chuỗi vỡ đầu tiên; nil khi toàn chuỗi đúng.
	Break *chain.Break
	// StampProblems là các seq có token TSA không kiểm được.
	StampProblems []int64
	// Unstamped là số mắt không có token TSA.
	Unstamped int
	// Anchors là số dòng blockchain_anchor đã kiểm.
	Anchors int
	// AnchorStampProblems là các lô có token TSA mức lô không kiểm được trên merkle_root.
	AnchorStampProblems []string
	// AnchorsUnstamped là số lô chưa có dấu thời gian mức lô (đang chờ TSA).
	AnchorsUnstamped int
}

// pageSize là số mắt đọc mỗi trang.
const pageSize = 1000

// Verifier chạy kiểm.
type Verifier struct {
	Store    Walker
	TSATrust *x509.CertPool
	Interval time.Duration
	Logger   *slog.Logger
}

// RunOnce kiểm toàn chuỗi một lượt. Gặp mắt vỡ đầu tiên thì dừng (phần sau đều vỡ theo).
func (v *Verifier) RunOnce(ctx context.Context) (Report, error) {
	var rep Report
	n, err := v.Store.WalkChain(ctx, pageSize, func(l chain.Link, prev []byte, st store.StoredStamp) error {
		if err := chain.Check(l, prev); err != nil {
			var br chain.Break
			if errors.As(err, &br) {
				rep.Break = &br
			}
			return err
		}
		if st.Token == nil {
			rep.Unstamped++
		} else if v.TSATrust != nil {
			if _, err := tsa.VerifyToken(st.Token, st.RecordHash, v.TSATrust); err != nil {
				rep.StampProblems = append(rep.StampProblems, l.Seq)
			}
		}
		return nil
	})
	rep.Links = n
	if rep.Break != nil {
		return rep, nil
	}
	if err != nil {
		return rep, err
	}
	rep.Anchors, err = v.Store.WalkAnchorStamps(ctx, pageSize, func(a store.AnchorStamp) error {
		if a.Token == nil {
			rep.AnchorsUnstamped++
		} else if v.TSATrust != nil {
			if _, err := tsa.VerifyToken(a.Token, a.MerkleRoot, v.TSATrust); err != nil {
				rep.AnchorStampProblems = append(rep.AnchorStampProblems, a.AnchorID)
			}
		}
		return nil
	})
	return rep, err
}

// Run chạy định kỳ đến khi ctx huỷ.
func (v *Verifier) Run(ctx context.Context) error {
	t := time.NewTicker(v.Interval)
	defer t.Stop()
	for {
		v.report(ctx)
		select {
		case <-ctx.Done():
			return nil
		case <-t.C:
		}
	}
}

func (v *Verifier) report(ctx context.Context) {
	rep, err := v.RunOnce(ctx)
	switch {
	case err != nil && ctx.Err() == nil:
		v.Logger.ErrorContext(ctx, "kiểm toàn vẹn chuỗi băm không chạy hết", slog.String("error", err.Error()))
	case rep.Break != nil:
		v.Logger.ErrorContext(ctx, "CHUỖI BĂM VỠ: có bản ghi bị sửa hoặc mắt chuỗi sai",
			slog.Int64("seq", rep.Break.Seq), slog.String("reason", rep.Break.Reason), slog.Int("links_checked", rep.Links))
	case len(rep.StampProblems) > 0 || len(rep.AnchorStampProblems) > 0:
		v.Logger.ErrorContext(ctx, "dấu thời gian TSA không kiểm được", slog.Any("seqs", rep.StampProblems),
			slog.Any("anchor_ids", rep.AnchorStampProblems))
	default:
		v.Logger.InfoContext(ctx, "chuỗi băm toàn vẹn", slog.Int("links", rep.Links), slog.Int("unstamped", rep.Unstamped),
			slog.Int("anchors", rep.Anchors), slog.Int("anchors_unstamped", rep.AnchorsUnstamped))
	}
}
