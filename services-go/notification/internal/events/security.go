package events

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/google/uuid"

	"gddd-cantho/libs/go/kafka"
	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/retry"
	"gddd-cantho/services-go/notification/internal/dispatch"
	"gddd-cantho/services-go/notification/internal/template"
)

// SessionRevokedTemplate là mẫu thông báo QT-SS8 (dữ liệu khởi tạo seed/officer_session_revoked.json).
const SessionRevokedTemplate = "officer_session_revoked"

// noReason là nội dung biến reason khi sự kiện không mang lý do (thu hồi do hệ thống).
const noReason = "Không ghi lý do"

// sessionRevoked xử lý security.session_revoked v1 (contracts/events/schemas): báo chủ tài khoản
// trong ứng dụng khi người khác thu hồi phiên (QT-SS8), kèm lý do (payload.reason) và người thực
// hiện (envelope.actor.label). Tự thu hồi, tự đăng xuất (revoked_by_self) không báo.
func (h *Handler) sessionRevoked(ctx context.Context, env kafka.Envelope) error {
	if env.EventVersion != 1 {
		return retry.Permanent(fmt.Errorf("security.session_revoked phiên bản %d chưa hỗ trợ", env.EventVersion))
	}
	var pl struct {
		Sid           string     `json:"sid"`
		OfficerID     string     `json:"officer_id"`
		RevokedUntil  *time.Time `json:"revoked_until"`
		RevokedBySelf *bool      `json:"revoked_by_self"`
		Reason        *string    `json:"reason"`
	}
	if err := decode(env, &pl); err != nil {
		return retry.Permanent(fmt.Errorf("security.session_revoked: %w", err))
	}
	if pl.Sid == "" || uuid.Validate(pl.OfficerID) != nil || pl.RevokedUntil == nil || pl.RevokedBySelf == nil {
		return retry.Permanent(errors.New("security.session_revoked: thiếu sid, officer_id, revoked_until hoặc revoked_by_self"))
	}
	if *pl.RevokedBySelf {
		return nil
	}
	officerID := strings.ToLower(pl.OfficerID)
	t := dispatch.Task{SchemaVersion: dispatch.TaskSchemaVersion,
		DedupKey:     SessionRevokedTemplate + ":" + officerID + ":" + env.EventID,
		TemplateCode: SessionRevokedTemplate, Channel: "in_app",
		Recipient: dispatch.Recipient{Kind: "officer", ID: officerID},
		Variables: map[string]string{
			"actor_label": safeValue(env.Actor.Label, "Không xác định"),
			"revoked_at":  env.OccurredAt.In(displayZone).Format("15:04 02/01/2006"),
			"reason":      safeValue(deref(pl.Reason), noReason),
		}}
	if err := enqueue(ctx, h.Publisher, env.EventID, SessionRevokedTemplate, officerID, t); err != nil {
		return err
	}
	h.Logger.InfoContext(ctx, "đã xếp thông báo thu hồi phiên cho chủ tài khoản", slog.String("event_id", env.EventID),
		slog.String("officer_id", officerID))
	return nil
}

func deref(p *string) string {
	if p == nil {
		return ""
	}
	return *p
}

// safeValue chuẩn hoá giá trị tự do (lý do, nhãn người thực hiện) thành biến mẫu: che dữ liệu
// cá nhân dạng rõ (QT-E3; lý do do người thu hồi viết có thể chứa số điện thoại), bỏ cú pháp mẫu,
// cắt về MaxValueRunes; rỗng thì dùng def.
func safeValue(s, def string) string {
	s = strings.TrimSpace(golog.RedactString(s))
	s = strings.ReplaceAll(s, "{{", "{ {")
	if utf8.RuneCountInString(s) > template.MaxValueRunes {
		s = string([]rune(s)[:template.MaxValueRunes-1]) + "…"
	}
	if s == "" {
		return def
	}
	return s
}
