// Package verify tra cứu mã xác minh của công dân (docs/04 mục 3.16, docs/09 mục 9.11): đúng bốn
// trường is_valid, anchored_at, event_category, integrity_status; integrity_status tính trên lớp
// đang là primary của lô qua interface Adapter.
//
// CẦN CHỐT: T0.5-VERIFICATION-CODE (CC-103) — nguồn của mã xác minh chưa chốt và lược đồ
// db/blockchain chưa có cột lưu mã. Vì vậy service KHÔNG phát mã nào (RecordAnchorStatus không bao
// giờ có verification_code) và Resolver mặc định (Unassigned) không giải được mã nào: mọi mã đúng
// định dạng đi nhánh is_valid = false (QT-VC1). Không sinh mã tạm, không sinh mã giả.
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

// Unassigned là Resolver khi chưa có nguồn mã (CC-103): không mã nào tra được.
type Unassigned struct{}

// Resolve luôn trả không tìm thấy.
func (Unassigned) Resolve(context.Context, string) (store.RecordKey, bool, error) {
	return store.RecordKey{}, false, nil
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
