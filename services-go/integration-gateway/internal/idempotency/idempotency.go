// Package idempotency giữ khoá Idempotency-Key theo docs/04 mục 1.6: lưu khoá cùng băm thân yêu
// cầu 24 giờ; cùng khoá cùng thân đã xong thì phát lại phản hồi; đang xử lý thì 409
// CONFLICT_DUPLICATE; khác thân thì 409 IDEMPOTENCY_KEY_REUSED.
//
// Lưu trên Redis của service (cùng cụm với kho khử trùng sự kiện). Khoá gắn với cán bộ gọi để
// hai cán bộ trùng khoá không thấy phản hồi của nhau.
package idempotency

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"regexp"
	"time"

	"github.com/redis/go-redis/v9"
)

// Retention là thời hạn giữ khoá (docs/04 mục 1.6).
const Retention = 24 * time.Hour

// PendingTTL là thời hạn của dấu "đang xử lý": tiến trình chết giữa chừng thì khoá tự nhả sau
// khoảng này. Đề xuất của service; một yêu cầu quản trị không chạy lâu hơn vậy.
const PendingTTL = 2 * time.Minute

// Lỗi của Begin.
var (
	ErrInProgress = errors.New("khoá đang được xử lý")
	ErrReused     = errors.New("khoá đã dùng cho thân yêu cầu khác")
)

var keyPattern = regexp.MustCompile(`^[0-9A-Za-z-]{1,64}$`)

// ValidKey kiểm khoá: UUID hoặc ULID, tối đa 64 ký tự (docs/04 mục 1.6).
func ValidKey(k string) bool { return keyPattern.MatchString(k) }

// Stored là phản hồi đã lưu.
type Stored struct {
	Status int             `json:"status"`
	Body   json.RawMessage `json:"body"`
}

type record struct {
	BodyHash string  `json:"body_hash"`
	Done     bool    `json:"done"`
	Result   *Stored `json:"result,omitempty"`
}

// Store là kho khoá.
type Store interface {
	// Begin giữ khoá cho thân có băm bodyHash. Trả replay khác nil khi lần trước đã xong.
	Begin(ctx context.Context, scope, key, bodyHash string) (replay *Stored, err error)
	// Complete lưu phản hồi thành công.
	Complete(ctx context.Context, scope, key, bodyHash string, res Stored) error
	// Abort nhả khoá khi xử lý thất bại, để gọi lại được.
	Abort(ctx context.Context, scope, key string) error
}

// Redis là Store trên Redis.
type Redis struct {
	client  redis.UniversalClient
	service string
}

// NewRedis dựng kho trên client có sẵn. service là tiền tố khoá.
func NewRedis(c redis.UniversalClient, service string) *Redis {
	return &Redis{client: c, service: service}
}

func (r *Redis) k(scope, key string) string {
	return r.service + ":idempotency:" + scope + ":" + key
}

// Begin xem Store.Begin.
func (r *Redis) Begin(ctx context.Context, scope, key, bodyHash string) (*Stored, error) {
	pending, err := json.Marshal(record{BodyHash: bodyHash})
	if err != nil {
		return nil, err
	}
	ok, err := r.client.SetNX(ctx, r.k(scope, key), pending, PendingTTL).Result()
	if err != nil {
		return nil, fmt.Errorf("giữ khoá chống trùng: %w", err)
	}
	if ok {
		return nil, nil
	}
	raw, err := r.client.Get(ctx, r.k(scope, key)).Bytes()
	if errors.Is(err, redis.Nil) {
		return nil, ErrInProgress // vừa hết hạn giữa hai lệnh: coi như đang xử lý, gọi lại sau
	}
	if err != nil {
		return nil, fmt.Errorf("đọc khoá chống trùng: %w", err)
	}
	var rec record
	if err := json.Unmarshal(raw, &rec); err != nil {
		return nil, fmt.Errorf("đọc khoá chống trùng: %w", err)
	}
	switch {
	case rec.BodyHash != bodyHash:
		return nil, ErrReused
	case !rec.Done || rec.Result == nil:
		return nil, ErrInProgress
	default:
		return rec.Result, nil
	}
}

// Complete xem Store.Complete.
func (r *Redis) Complete(ctx context.Context, scope, key, bodyHash string, res Stored) error {
	raw, err := json.Marshal(record{BodyHash: bodyHash, Done: true, Result: &res})
	if err != nil {
		return err
	}
	if err := r.client.Set(ctx, r.k(scope, key), raw, Retention).Err(); err != nil {
		return fmt.Errorf("lưu kết quả chống trùng: %w", err)
	}
	return nil
}

// Abort xem Store.Abort.
func (r *Redis) Abort(ctx context.Context, scope, key string) error {
	if err := r.client.Del(ctx, r.k(scope, key)).Err(); err != nil {
		return fmt.Errorf("nhả khoá chống trùng: %w", err)
	}
	return nil
}
