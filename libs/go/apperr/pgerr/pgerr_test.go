package pgerr

import (
	"errors"
	"fmt"
	"testing"

	"github.com/jackc/pgx/v5/pgconn"

	"gddd-cantho/libs/go/apperr"
)

func TestTranslateFollowsDocs04Table(t *testing.T) {
	cases := []struct {
		name       string
		pg         pgconn.PgError
		code       apperr.Code
		reason     string
		detailFrom string
	}{
		{"23505 thường", pgconn.PgError{Code: "23505", ConstraintName: "uq_listing_case"}, apperr.ConflictDuplicate, "", ""},
		{"23505 hồ sơ độc quyền", pgconn.PgError{Code: "23505", ConstraintName: ExclusiveOpenCaseIndex, Message: "duplicate"}, apperr.CaseTypeIncompatible, "duplicate", ""},
		{"23503", pgconn.PgError{Code: "23503", ConstraintName: "fk_case_parcel"}, apperr.ValidationFailed, "", "fk_case_parcel"},
		{"23502", pgconn.PgError{Code: "23502", ColumnName: "parcel_id"}, apperr.ValidationFailed, "", "parcel_id"},
		{"23514 thường", pgconn.PgError{Code: "23514", ConstraintName: "chk_area_positive"}, apperr.ValidationFailed, "chk_area_positive", "chk_area_positive"},
		{"23514 một phần thửa", pgconn.PgError{Code: "23514", ConstraintName: PartialCaseCheck, Message: "m"}, apperr.CasePartialScopeUndefined, "m", ""},
		{"23000 trigger nhận ra", pgconn.PgError{Code: "23000", Message: "Thua dat dang co ho so CT-1"}, apperr.CaseTypeIncompatible, "Thua dat dang co ho so CT-1", ""},
		{"P0001 trigger nhận ra", pgconn.PgError{Code: "P0001", Message: "Thoi han thue den 2030"}, apperr.CaseLeaseTermExceedsLandTerm, "Thoi han thue den 2030", ""},
		{"23000 không nhận ra", pgconn.PgError{Code: "23000", Message: "bang chi them"}, apperr.InternalError, "bang chi them", ""},
		{"P0001 không nhận ra", pgconn.PgError{Code: "P0001", Message: "khac"}, apperr.InternalError, "khac", ""},
		{"40001", pgconn.PgError{Code: "40001"}, apperr.ConflictStaleVersion, "", ""},
		{"40P01", pgconn.PgError{Code: "40P01"}, apperr.ConflictStaleVersion, "", ""},
		{"42501 chính sách hàng", pgconn.PgError{Code: "42501", Message: "new row violates row-level security policy for table \"x\""}, apperr.DataScopeDenied, "", ""},
		{"42501 khác", pgconn.PgError{Code: "42501", Message: "permission denied for table x"}, apperr.PermissionDenied, "", ""},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			pg := tc.pg
			wrapped := fmt.Errorf("lưu hồ sơ: %w", &pg)
			got, ok := Translate(wrapped)
			if !ok {
				t.Fatalf("không dịch được %s", pg.Code)
			}
			if got.Code != tc.code || got.Reason != tc.reason {
				t.Fatalf("được %s reason=%q, cần %s reason=%q", got.Code, got.Reason, tc.code, tc.reason)
			}
			if tc.detailFrom != "" && (len(got.Details) != 1 || got.Details[0].Field != tc.detailFrom) {
				t.Fatalf("details %+v, cần trường %q", got.Details, tc.detailFrom)
			}
			if !errors.Is(got, &pg) && !errors.As(got, new(*pgconn.PgError)) {
				t.Fatal("mất lỗi gốc")
			}
		})
	}
}

func TestUniqueViolationDoesNotLeakConstraintName(t *testing.T) {
	got, _ := Translate(&pgconn.PgError{Code: "23505", ConstraintName: "uq_secret_name"})
	if got.Reason != "" || len(got.Details) != 0 {
		t.Fatalf("lộ tên ràng buộc: %+v", got)
	}
}

func TestOtherErrorsAreNotTranslated(t *testing.T) {
	if _, ok := Translate(errors.New("x")); ok {
		t.Fatal("lỗi không phải PgError")
	}
	if _, ok := Translate(&pgconn.PgError{Code: "57014"}); ok {
		t.Fatal("SQLSTATE ngoài bảng")
	}
	if _, ok := Translate(nil); ok {
		t.Fatal("nil")
	}
}
