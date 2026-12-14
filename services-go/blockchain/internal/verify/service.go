// Package verify tra cứu mã xác minh của công dân (docs/04 mục 3.16, docs/09 mục 9.11): đúng bốn
// trường is_valid, anchored_at, event_category, integrity_status; integrity_status tính trên lớp
// đang là primary của lô qua interface Adapter.
//
// Mã tra trong bảng blockchain.verification_code (task T2.3e theo hợp đồng T2.C10, QT-VC9, QT-VC10):
// mã -> (record_type, record_id) -> lô primary hiện tại -> integrity_status. Mã đúng định dạng mà không
// có trong bảng đi nhánh is_valid = false (QT-VC1), không lộ thông tin nào khác.
// CẦN CHỐT: CC-103 — nguồn của mã xác minh còn mở; đây là đề xuất mặc định của T2.C10.
package verify

import (
	"context"
	"errors"
	"regexp"
	"time"

	"gddd-cantho/services-go/blockchain/internal/ledger"
	"gddd-cantho/services-go/blockchain/internal/store"
)

// codeRe là định dạng mã công khai của OpenAPI (minLength 22, maxLength 64, ^[A-Za-z0-9_-]+$).
var codeRe = regexp.MustCompile(`^[A-Za-z0-9_-]{22,64}$`)

// ValidFormat kiểm định dạng mã (QT-VC2: sai định dạng trả 400).
func ValidFormat(code string) bool { return codeRe.MatchString(code) }

// Resolver giải mã xác minh về bản ghi đã ghi mốc. Chỉ khớp đúng toàn bộ mã, không tiền tố.
type Resolver interface {
	Resolve(ctx context.Context, code string) (key store.RecordKey, found bool, err error)
}

// CodeLookup giải mã trong bảng verification_code (store.Store hiện thực).
type CodeLookup interface {
	RecordForVerificationCode(ctx context.Context, code string) (store.RecordKey, bool, error)
}

// TableResolver là Resolver đọc bảng blockchain.verification_code: khớp đúng toàn bộ mã.
type TableResolver struct {
	Codes CodeLookup
}

// Resolve tra mã trong bảng.
func (r TableResolver) Resolve(ctx context.Context, code string) (store.RecordKey, bool, error) {
	return r.Codes.RecordForVerificationCode(ctx, code)
}

// Result là đúng bốn trường của VerificationCodeResult. Thêm trường phải qua rà soát an toàn
// thông tin (QT-VC8).
type Result struct {
	IsValid         bool       `json:"is_valid"`
	AnchoredAt      *time.Time `json:"anchored_at"`
	EventCategory   *string    `json:"event_category"`
	IntegrityStatus *string    `json:"integrity_status"`
}

// Invalid là kết quả chung cho mã không tồn tại và mã không được tra cứu (QT-VC1).
var Invalid = Result{}

// Store là phần store mà tra cứu dùng.
type Store interface {
	RecordStatuses(ctx context.Context, keys []store.RecordKey) ([]store.RecordStatus, error)
	CategoryForRecord(ctx context.Context, rt ledger.RecordType, id string) (*string, error)
	BatchOf(ctx context.Context, a store.Anchor) (ledger.Batch, error)
}

// Service tra cứu.
type Service struct {
	Resolver Resolver
	Store    Store
	Registry *ledger.Registry
}

// Ba giá trị IntegrityStatus của OpenAPI.
const (
	integrityConfirmed = "confirmed"
	integrityPending   = "pending"
	integrityFailed    = "failed"
)

// Lookup tra một mã đã đúng định dạng.
func (s *Service) Lookup(ctx context.Context, code string) (Result, error) {
	key, found, err := s.Resolver.Resolve(ctx, code)
	if err != nil || !found {
		return Invalid, err
	}
	sts, err := s.Store.RecordStatuses(ctx, []store.RecordKey{key})
	if err != nil || len(sts) == 0 {
		return Invalid, err
	}
	st := sts[0]
	category, err := s.Store.CategoryForRecord(ctx, key.RecordType, key.RecordID)
	if err != nil || category == nil {
		// Không có bản ghi kiểm toán mang bản ghi này thì không nói được loại sự kiện.
		return Invalid, err
	}
	var primary *store.AnchorView
	for i := range st.Anchors {
		if st.Anchors[i].Role == ledger.RolePrimary {
			primary = &st.Anchors[i]
		}
	}
	if primary == nil {
		return Invalid, nil
	}
	status := s.integrity(ctx, *primary)
	res := Result{IsValid: true, EventCategory: category, IntegrityStatus: &status}
	if primary.Status == ledger.StatusConfirmed {
		res.AnchoredAt = primary.ConfirmedAt
	}
	return res, nil
}

// integrity tính trạng thái toàn vẹn hợp nhất trên lớp primary (docs/04 mục 3.16). Lớp primary
// SUBMITTED trả pending (đề xuất trong contracts/proto). Lớp secondary không ảnh hưởng kết quả.
func (s *Service) integrity(ctx context.Context, a store.AnchorView) string {
	switch a.Status {
	case ledger.StatusFailed:
		return integrityFailed
	case ledger.StatusConfirmed:
	default:
		return integrityPending
	}
	adapter, err := s.Registry.For(a.Network)
	if err != nil {
		return integrityPending
	}
	batch, err := s.Store.BatchOf(ctx, a.Anchor)
	if err != nil {
		return integrityPending
	}
	if err := adapter.Verify(ctx, batch); err != nil {
		if errors.Is(err, ledger.ErrIntegrity) {
			return integrityFailed
		}
		return integrityPending
	}
	return integrityConfirmed
}
