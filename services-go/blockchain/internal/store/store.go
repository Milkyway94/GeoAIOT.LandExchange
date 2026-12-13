// Package store đọc ghi schema blockchain bằng tài khoản svc_blockchain (db/blockchain/migrations,
// V002: SELECT, INSERT trên ba bảng bất biến audit_log, transaction_hash_chain,
// anchor_record_link; SELECT, INSERT, UPDATE trên blockchain_anchor, outbox_event).
//
// Không có câu UPDATE hay DELETE nào trên ba bảng bất biến. Từ db/blockchain V003 trigger
// enforce_hash_chain_link tự cấp lại seq bằng nextval() SAU khi lấy khoá 761001, nên thứ tự seq
// bằng thứ tự nối chuỗi mà không cần bên gọi. Service vẫn lấy khoá chainLockKey ở đầu giao dịch ghi
// chuỗi (task T2.3b xét giữ): khoá khuyến nghị cùng giao dịch lấy lại được nên trigger không chờ thêm,
// và khoá này còn tuần tự hoá bước "đọc mắt đã có rồi mới nối" (findChain trước insertChain) để hai
// giao dịch đồng thời không cùng nối một (record_type, record_id).
package store

import (
	"context"
	"errors"
	"fmt"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"

	"gddd-cantho/libs/go/apperr"
	"gddd-cantho/libs/go/apperr/pgerr"
)

// chainLockKey bằng khoá trong hàm enforce_hash_chain_link (db/blockchain V001, V003).
const chainLockKey = 761001

// batchLockKey là khoá khuyến nghị riêng của bước gom lô (đề xuất của T2.3), để nhiều bản sao
// service không dựng hai lô trùng bản ghi.
const batchLockKey = 761002

// Store bọc pool kết nối ghi và pool đọc (read replica; trùng pool ghi khi không cấu hình).
type Store struct {
	pool *pgxpool.Pool
	read *pgxpool.Pool
	// codeGen sinh mã xác minh; nil là NewVerificationCode (vcode.go).
	codeGen func() (string, error)
}

func openPool(ctx context.Context, url string) (*pgxpool.Pool, error) {
	cfg, err := pgxpool.ParseConfig(url)
	if err != nil {
		return nil, fmt.Errorf("đọc chuỗi kết nối PostgreSQL: %w", err)
	}
	pool, err := pgxpool.NewWithConfig(ctx, cfg)
	if err != nil {
		return nil, fmt.Errorf("mở pool PostgreSQL: %w", err)
	}
	if err := pool.Ping(ctx); err != nil {
		pool.Close()
		return nil, fmt.Errorf("kết nối PostgreSQL: %w", err)
	}
	return pool, nil
}

// Open mở pool ghi và, nếu readURL khác rỗng, pool đọc.
func Open(ctx context.Context, url, readURL string) (*Store, error) {
	pool, err := openPool(ctx, url)
	if err != nil {
		return nil, err
	}
	s := &Store{pool: pool, read: pool}
	if readURL != "" {
		if s.read, err = openPool(ctx, readURL); err != nil {
			pool.Close()
			return nil, err
		}
	}
	return s, nil
}

// Close đóng các pool.
func (s *Store) Close() {
	if s.read != s.pool {
		s.read.Close()
	}
	s.pool.Close()
}

// Ping kiểm kết nối ghi (readiness).
func (s *Store) Ping(ctx context.Context) error { return s.pool.Ping(ctx) }

func (s *Store) tx(ctx context.Context, fn func(pgx.Tx) error) (err error) {
	t, err := s.pool.Begin(ctx)
	if err != nil {
		return fmt.Errorf("mở giao dịch: %w", err)
	}
	defer func() {
		if err != nil {
			_ = t.Rollback(context.WithoutCancel(ctx))
		}
	}()
	if err = fn(t); err != nil {
		return err
	}
	if err = t.Commit(ctx); err != nil {
		return fmt.Errorf("commit: %w", err)
	}
	return nil
}

func lockChain(ctx context.Context, t pgx.Tx) error {
	if _, err := t.Exec(ctx, `SELECT pg_advisory_xact_lock($1)`, int64(chainLockKey)); err != nil {
		return fmt.Errorf("khoá chuỗi băm: %w", err)
	}
	return nil
}

// IsDataError cho biết lỗi là lỗi dữ liệu: thử lại không giải quyết được. Lớp 23 (vi phạm ràng buộc,
// không có phân vùng) dịch bằng libs/go apperr/pgerr (bảng docs/04 mục 1.5) thành mã nghiệp vụ; lớp 22
// (sai kiểu, sai định dạng) pgerr không ánh xạ nên đọc SQLSTATE qua interface SQLState() của lỗi driver.
// Xung đột tuần tự hoá, thiếu quyền và trigger không nhận ra (INTERNAL_ERROR) không phải lỗi dữ liệu.
func IsDataError(err error) bool {
	if e, ok := pgerr.Translate(err); ok {
		switch e.Code {
		case apperr.ConflictStaleVersion, apperr.PermissionDenied, apperr.DataScopeDenied, apperr.InternalError:
			return false
		}
		return true
	}
	var st interface{ SQLState() string }
	if errors.As(err, &st) {
		code := st.SQLState()
		return len(code) == 5 && code[:2] == "22"
	}
	return false
}
