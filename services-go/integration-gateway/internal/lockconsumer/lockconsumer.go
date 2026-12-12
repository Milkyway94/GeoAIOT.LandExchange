// Package lockconsumer tiêu thụ parcel.locked (topic gddd.domain.parcel theo catalog.yaml) để
// đặt sync_error_queue.locked_parcel = true cho bản ghi lỗi đồng bộ đã gây khoá thửa (docs/05
// mục 5.11 nguyên tắc 2; catalog.yaml consumers của parcel.locked, thêm ở T1.C5).
//
// Khử trùng theo event_id, thử lại và dead letter do libs/go/kafka.Consumer đảm nhận (QT-E1,
// QT-E2). Các sự kiện khác trên cùng topic (parcel.created, parcel.unlocked...) bị bỏ qua.
package lockconsumer

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"regexp"

	"gddd-cantho/libs/go/kafka"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/integration-gateway/internal/store"
)

// EventName là tên sự kiện tiêu thụ.
const EventName = "parcel.locked"

// Topic là topic Kafka của sự kiện (catalog.yaml kafka_topic).
var Topic = kafka.TopicForEvent(EventName)

var uuidPattern = regexp.MustCompile(`^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$`)

// Store là phần store mà bộ tiêu thụ dùng.
type Store interface {
	MarkParcelLocked(ctx context.Context, syncErrorID, parcelID string) (bool, error)
}

// Handler xử lý parcel.locked.
type Handler struct {
	Store  Store
	Logger *slog.Logger
}

// payload là phần payload của parcel.locked v1 mà service dùng; trường lạ bị bỏ qua (QT-E4).
type payload struct {
	ParcelID    string `json:"parcel_id"`
	SyncStatus  string `json:"sync_status"`
	SyncErrorID string `json:"sync_error_id"`
}

// Handle là kafka.Handler. Payload sai hoặc không có bản ghi lỗi khớp là lỗi không thử lại
// (chuyển dead letter để quản trị hệ thống xem), lỗi cơ sở dữ liệu thì thử lại.
func (h *Handler) Handle(ctx context.Context, env kafka.Envelope) error {
	if env.EventName != EventName {
		return nil
	}
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("parcel.locked phiên bản %d chưa hỗ trợ", env.EventVersion))
	}
	var p payload
	if err := json.Unmarshal(env.Payload, &p); err != nil {
		return retry.Permanent(fmt.Errorf("đọc payload parcel.locked: %w", err))
	}
	if !uuidPattern.MatchString(p.ParcelID) || !uuidPattern.MatchString(p.SyncErrorID) {
		return retry.Permanent(errors.New("payload parcel.locked thiếu parcel_id hoặc sync_error_id dạng UUID"))
	}
	changed, err := h.Store.MarkParcelLocked(ctx, p.SyncErrorID, p.ParcelID)
	if errors.Is(err, store.ErrSyncErrorNotFound) {
		return retry.Permanent(err)
	}
	if err != nil {
		return err
	}
	h.Logger.InfoContext(ctx, "đánh dấu lỗi đồng bộ đã gây khoá thửa", slog.String("sync_error_id", p.SyncErrorID),
		slog.String("parcel_id", p.ParcelID), slog.Bool("changed", changed))
	return nil
}
