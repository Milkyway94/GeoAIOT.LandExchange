// Package pgerr ánh xạ lỗi PostgreSQL (pgconn.PgError) sang mã chương 04 theo bảng "Ánh xạ lỗi cơ sở dữ liệu
// dùng chung" ở docs/04 mục 1.5 (task T2.C3, đề xuất của tài liệu; hiện thực ở task T2.12). Bản .NET tương ứng
// là Gddd.Errors.DatabaseConstraintErrors và Gddd.Errors.DatabaseErrors; hai bản phải cho cùng một kết quả.
//
//   - 23000, P0001 (trigger): khớp đoạn nguyên văn của RAISE EXCEPTION sang một trong chín mã ràng buộc cơ sở
//     dữ liệu, kèm reason nguyên văn; không khớp thì INTERNAL_ERROR kèm reason nguyên văn (QT-ER3).
//   - 23505: CONFLICT_DUPLICATE, không đưa tên ràng buộc ra ngoài; riêng uq_case_exclusive_open là
//     CASE_TYPE_INCOMPATIBLE.
//   - 23503: VALIDATION_FAILED. 23502: VALIDATION_FAILED, trường là tên cột.
//   - 23514: VALIDATION_FAILED, reason là tên ràng buộc; riêng chk_case_partial là CASE_PARTIAL_SCOPE_UNDEFINED.
//   - 40001, 40P01: CONFLICT_STALE_VERSION. Thử lại trong service (retry) là việc của bên gọi; hàm này dựng mã
//     trả ra khi đã hết lượt.
//   - 42501: thông điệp chính sách hàng ("row-level security") là DATA_SCOPE_DENIED, còn lại PERMISSION_DENIED,
//     theo docs/06 mục 3.3 và bản .NET. CẦN CHỐT: T2.12-SQLSTATE-42501 — docs/04 mục 1.5 ghi 42501 là
//     500 INTERNAL_ERROR, mâu thuẫn docs/06; chờ contract-owner thống nhất.
package pgerr

import (
	"errors"
	"strings"

	"github.com/jackc/pgx/v5/pgconn"

	"gddd-cantho/libs/go/apperr"
)

// SQLSTATE được ánh xạ.
const (
	IntegrityConstraintViolation = "23000"
	RaiseException               = "P0001"
	NotNullViolation             = "23502"
	ForeignKeyViolation          = "23503"
	UniqueViolation              = "23505"
	CheckViolation               = "23514"
	SerializationFailure         = "40001"
	DeadlockDetected             = "40P01"
	InsufficientPrivilege        = "42501"
)

// Tên ràng buộc có mã riêng (db/shared).
const (
	ExclusiveOpenCaseIndex = "uq_case_exclusive_open"
	PartialCaseCheck       = "chk_case_partial"
)

const rowLevelSecurityMarker = "row-level security"

// triggerMessages: đoạn nguyên văn của RAISE EXCEPTION trong db/ → mã. Đổi thông điệp ở db/ thì sửa bảng này và
// bảng cùng tên trong Gddd.Errors.DatabaseConstraintErrors.
var triggerMessages = []struct {
	fragment string
	code     apperr.Code
}{
	{"Chua nap ma tran tuong thich", apperr.CompatibilityMatrixNotLoaded},
	{"Thua dat dang co ho so", apperr.CaseTypeIncompatible},
	{"Hai ho so cung ton tai tren thua dat nay phai la ho so mot phan", apperr.CasePartialScopeRequired},
	{"Tong dien tich cac phan dang bi rang buoc", apperr.CasePartialAreaExceeded},
	{"thieu ben tham gia vai", apperr.CasePartyRoleMissing},
	{"thieu dieu khoan", apperr.CaseTypeDetailMissing},
	{"thieu can cu thua ke", apperr.CaseTypeDetailMissing},
	{"tong ty le phan nhan", apperr.CaseInheritanceShareInvalid},
	{"tong dien tich phan nhan", apperr.CaseInheritanceShareInvalid},
	{"Thoi han thue den", apperr.CaseLeaseTermExceedsLandTerm},
}

// Translate tìm trong chuỗi lỗi một *pgconn.PgError có SQLSTATE thuộc bảng trên và dựng lỗi nghiệp vụ, giữ lỗi
// gốc làm cause. Không có hoặc SQLSTATE khác thì trả (nil, false).
func Translate(err error) (*apperr.Error, bool) {
	var pg *pgconn.PgError
	if !errors.As(err, &pg) {
		return nil, false
	}
	e := translate(pg, err)
	return e, e != nil
}

func translate(pg *pgconn.PgError, cause error) *apperr.Error {
	with := apperr.WithCause(cause)
	switch pg.Code {
	case IntegrityConstraintViolation, RaiseException:
		return fromTrigger(pg.Message, cause)
	case UniqueViolation:
		if pg.ConstraintName == ExclusiveOpenCaseIndex {
			return apperr.New(apperr.CaseTypeIncompatible, apperr.WithReason(pg.Message), with)
		}
		return apperr.New(apperr.ConflictDuplicate, with)
	case CheckViolation:
		if pg.ConstraintName == PartialCaseCheck {
			return apperr.New(apperr.CasePartialScopeUndefined, apperr.WithReason(pg.Message), with)
		}
		name := orDefault(pg.ConstraintName, "constraint")
		return apperr.New(apperr.ValidationFailed, apperr.WithReason(name),
			apperr.WithDetails(apperr.FieldDetail{Field: name, Issue: "check_violation"}), with)
	case ForeignKeyViolation:
		return apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: orDefault(pg.ConstraintName, "reference"), Issue: "foreign_key_violation"}), with)
	case NotNullViolation:
		return apperr.New(apperr.ValidationFailed,
			apperr.WithDetails(apperr.FieldDetail{Field: orDefault(pg.ColumnName, "field"), Issue: "not_null_violation"}), with)
	case SerializationFailure, DeadlockDetected:
		return apperr.New(apperr.ConflictStaleVersion, with)
	case InsufficientPrivilege:
		if strings.Contains(strings.ToLower(pg.Message), rowLevelSecurityMarker) {
			return apperr.New(apperr.DataScopeDenied, with)
		}
		return apperr.New(apperr.PermissionDenied, with)
	}
	return nil
}

func fromTrigger(reason string, cause error) *apperr.Error {
	for _, m := range triggerMessages {
		if strings.Contains(reason, m.fragment) {
			return apperr.New(m.code, apperr.WithReason(reason), apperr.WithCause(cause))
		}
	}
	// QT-ER3: không nhận ra thì INTERNAL_ERROR kèm reason nguyên văn.
	return apperr.New(apperr.InternalError, apperr.WithReason(reason), apperr.WithCause(cause))
}

func orDefault(s, def string) string {
	if s == "" {
		return def
	}
	return s
}
