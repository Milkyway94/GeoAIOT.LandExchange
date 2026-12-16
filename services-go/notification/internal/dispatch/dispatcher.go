package dispatch

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"time"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/channel"
	"gddd-cantho/services-go/notification/internal/store"
	"gddd-cantho/services-go/notification/internal/template"
)

// Templates trả phiên bản mẫu dùng để gửi (store.ResolveTemplate: đọc notification_template và
// notification_template_version, chọn bằng template.Pick).
type Templates interface {
	ResolveTemplate(ctx context.Context, code string, pinned int, at time.Time) (template.Version, error)
}

// Store là phần store mà Dispatcher dùng.
type Store interface {
	Claim(ctx context.Context, n store.New) (store.Claimed, error)
	MarkSent(ctx context.Context, c store.Claimed) error
	MarkFailed(ctx context.Context, c store.Claimed, message string) error
}

// Dispatcher xử lý một tác vụ: chọn phiên bản mẫu, dựng nội dung, ghi dòng notification kèm
// template_version_no (chống trùng theo notification_dedup_key), gửi qua kênh, ghi kết quả.
//
// Khử trùng hai lớp: libs/go/rabbitmq bỏ thông điệp cùng message_id đã xử lý (Redis 24 giờ,
// QT-E1); Dispatcher bỏ tác vụ có dedup_key đã có trong notification_dedup_key (CSDL, không hết
// hạn, không phân vùng — db/notification V003 mục 2). Lỗi tạm thời
// trả về để consumer giao lại; hết 1 + 5 lần giao thì vào gddd.tasks.dlq (QT-E2). Lỗi dữ liệu
// đánh dấu retry.Permanent: vào dead letter ngay.
type Dispatcher struct {
	Templates Templates
	Store     Store
	// Senders theo kênh zalo, sms, email. in_app không cần Sender.
	Senders map[string]channel.Sender
	// Deployment là giá trị riêng của bản triển khai điền vào biến platform_name... của mẫu (cấu hình GDDD_LOCALITY_NAME...).
	Deployment template.Deployment
	Now        func() time.Time
	Logger     *slog.Logger
}

// Handle là rabbitmq.TaskHandler.
func (d *Dispatcher) Handle(ctx context.Context, del rabbitmq.Delivery) error {
	log := d.Logger.With(slog.String("message_id", del.MessageID), slog.Int("attempt", del.Attempt))
	t, err := ParseTask(del.Body, del.RoutingKey)
	if err != nil {
		log.ErrorContext(ctx, "tác vụ gửi thông báo sai hình dạng", slog.String("error", err.Error()))
		return retry.Permanent(err)
	}
	now := time.Now
	if d.Now != nil {
		now = d.Now
	}
	ver, err := d.Templates.ResolveTemplate(ctx, t.TemplateCode, t.TemplateVersion, now())
	if err != nil {
		if template.IsDataError(err) {
			return retry.Permanent(err)
		}
		return err
	}
	rendered, err := ver.Render(t.Channel, t.Variables, d.Deployment)
	if err != nil {
		return retry.Permanent(err)
	}
	log = log.With(slog.String("template", ver.Key()), slog.String("channel", t.Channel),
		slog.String("recipient_kind", t.Recipient.Kind), slog.String("address_masked", channel.MaskAddress(t.Address)))

	claimed, err := d.Store.Claim(ctx, store.New{
		Recipient: store.Recipient{Kind: t.Recipient.Kind, ID: t.Recipient.ID}, TemplateCode: ver.Code, TemplateVersionNo: ver.VersionNo,
		Channel: t.Channel, Topic: ver.Topic, Title: rendered.Title, Body: rendered.Body,
		CaseID: t.CaseID, DeepLink: t.DeepLink, DedupKey: t.StoredDedupKey(),
	})
	if err != nil {
		return err
	}
	log = log.With(slog.String("notification_id", claimed.ID))
	if claimed.Done() {
		if !claimed.Inserted {
			log.InfoContext(ctx, "bỏ qua tác vụ trùng: thông báo đã gửi", slog.String("status", claimed.Status))
		} else {
			log.InfoContext(ctx, "đã ghi thông báo trong ứng dụng")
		}
		return nil
	}
	sender, ok := d.Senders[t.Channel]
	if !ok {
		return retry.Permanent(fmt.Errorf("chưa cấu hình kênh %s", t.Channel))
	}
	ref, sendErr := sender.Send(ctx, channel.Message{NotificationID: claimed.ID, TemplateKey: ver.Key(),
		Address: t.Address, Title: rendered.Title, Body: rendered.Body})
	if sendErr != nil {
		msg := golog.RedactString(sendErr.Error())
		if err := d.Store.MarkFailed(ctx, claimed, msg); err != nil {
			return errors.Join(sendErr, err)
		}
		log.WarnContext(ctx, "gửi thông báo lỗi", slog.String("error", msg), slog.Bool("permanent", retry.IsPermanent(sendErr)))
		return sendErr
	}
	if err := d.Store.MarkSent(ctx, claimed); err != nil {
		// Đã gửi nhưng chưa ghi được: lần giao lại gửi tiếp với cùng notification.id làm khoá
		// chống trùng phía nhà cung cấp (tracking_id, client_ref, Message-ID).
		return err
	}
	log.InfoContext(ctx, "đã gửi thông báo", slog.String("provider_ref", ref))
	return nil
}
