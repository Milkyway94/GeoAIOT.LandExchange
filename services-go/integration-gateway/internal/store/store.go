// Package store đọc ghi sáu bảng tích hợp và hộp thư ra của integration-gateway trong schema
// land_parcel (CẦN CHỐT: T0.3-INTEGRATION-SCHEMA) bằng tài khoản svc_integration_gateway.
//
// Mọi thao tác ghi chạy trong giao dịch mở bằng tx: đầu giao dịch đặt sáu biến phiên của
// db/README.md mục "Gddd.DataScope phải đặt biến phiên thế nào" với app.actor_kind = 'system'
// (tài khoản dịch vụ), và sự kiện vào integration_outbox_event trong cùng giao dịch với thay
// đổi nghiệp vụ.
package store

import (
	"context"
	"errors"
	"fmt"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"

	"gddd-cantho/services-go/integration-gateway/internal/events"
)

// Store bọc pool kết nối.
type Store struct {
	pool *pgxpool.Pool
}

// Open mở pool kết nối và kiểm kết nối.
func Open(ctx context.Context, url string) (*Store, error) {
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
	return &Store{pool: pool}, nil
}

// Close đóng pool.
func (s *Store) Close() { s.pool.Close() }

// Ping kiểm kết nối (readiness).
func (s *Store) Ping(ctx context.Context) error { return s.pool.Ping(ctx) }

// sessionSQL đặt biến phiên cho tài khoản dịch vụ, sống trong giao dịch hiện hành.
const sessionSQL = `SELECT set_config('app.actor_kind', 'system', true),
       set_config('app.actor_id', '', true),
       set_config('app.roles', '{}', true),
       set_config('app.admin_unit_codes', '{}', true),
       set_config('app.city_wide', 'off', true),
       set_config('app.can_view_case_content', 'off', true)`

// tx chạy fn trong một giao dịch đã đặt biến phiên.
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
	if _, err = t.Exec(ctx, sessionSQL); err != nil {
		return fmt.Errorf("đặt biến phiên: %w", err)
	}
	if err = fn(t); err != nil {
		return err
	}
	if err = t.Commit(ctx); err != nil {
		return fmt.Errorf("commit: %w", err)
	}
	return nil
}

const insertOutboxSQL = `INSERT INTO land_parcel.integration_outbox_event
  (id, event_name, event_version, aggregate_type, aggregate_id, occurred_at,
   actor_kind, actor_id, actor_label, request_id, traceparent, payload)
VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)`

func insertOutbox(ctx context.Context, t pgx.Tx, evs ...events.Outbox) error {
	for _, e := range evs {
		if _, err := t.Exec(ctx, insertOutboxSQL, e.ID, e.EventName, e.EventVersion, e.AggregateType,
			e.AggregateID, e.OccurredAt, e.ActorKind, e.ActorID, e.ActorLabel, e.RequestID,
			e.Traceparent, []byte(e.Payload)); err != nil {
			return fmt.Errorf("ghi outbox %s: %w", e.EventName, err)
		}
	}
	return nil
}

// InsertOutbox ghi sự kiện độc lập (ví dụ kiểm toán webhook sai chữ ký) trong một giao dịch.
func (s *Store) InsertOutbox(ctx context.Context, evs ...events.Outbox) error {
	return s.tx(ctx, func(t pgx.Tx) error { return insertOutbox(ctx, t, evs...) })
}

// ErrNoJob báo không có phiên đồng bộ đang chờ.
var ErrNoJob = errors.New("không có phiên đồng bộ đang chờ")
