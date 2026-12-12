// Package dispatch xử lý tác vụ gửi thông báo trên RabbitMQ (exchange gddd.tasks, hàng đợi
// notification.dispatch.<kênh>, contracts/events/rabbitmq.yaml).
//
// CẦN CHỐT: T2.4-TASK-SCHEMA — rabbitmq.yaml ghi message_schema: null ("chương 04 chưa định
// nghĩa thông điệp tác vụ gửi thông báo"). Task dưới đây là đề xuất của task T2.4, đã ghi vào
// mục "Cần sửa hợp đồng" để contract-owner đưa vào contracts/events.
package dispatch

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"regexp"
	"slices"
	"strings"
	"unicode/utf8"

	"github.com/google/uuid"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/services-go/notification/internal/channel"
	"gddd-cantho/services-go/notification/internal/pii"
	"gddd-cantho/services-go/notification/internal/template"
)

// TaskType là thuộc tính type của thông điệp AMQP.
const TaskType = "notification.dispatch"

// TaskSchemaVersion là phiên bản hình dạng Task.
const TaskSchemaVersion = 1

// Recipient là người nhận: kind "citizen" (citizen.id) hoặc "officer" (officer.id).
type Recipient struct {
	Kind string `json:"kind"`
	ID   string `json:"id"`
}

// Task là thân thông điệp tác vụ gửi một thông báo qua một kênh tới một người nhận.
type Task struct {
	SchemaVersion int `json:"schema_version"`
	// DedupKey dạng <template_code>:<đối tượng>:<mốc> (docs/03 mục 10.8). Khoá lưu vào
	// notification.dedup_key là "<DedupKey>:<kênh>:<mã người nhận>", để một sự kiện gửi được
	// nhiều kênh, nhiều người mà mỗi cặp chỉ một lần. CẦN CHỐT: T2.4-DEDUP-SCOPE.
	DedupKey     string `json:"dedup_key"`
	TemplateCode string `json:"template_code"`
	// TemplateVersion = 0: phiên bản đang phát hành tại thời điểm xử lý.
	TemplateVersion int       `json:"template_version,omitempty"`
	Channel         string    `json:"channel"`
	Recipient       Recipient `json:"recipient"`
	// Address là số điện thoại (zalo, sms) hoặc thư điện tử (email); rỗng với in_app. Do
	// service nguồn lấy từ hồ sơ công dân đã đồng ý nhận qua kênh này (docs/09 mục quyền chủ thể
	// dữ liệu); notification-service không lưu địa chỉ. CẦN CHỐT: T2.4-RECIPIENT-CONTACT.
	Address   string            `json:"address,omitempty"`
	Variables map[string]string `json:"variables"`
	CaseID    *string           `json:"case_id,omitempty"`
	DeepLink  *string           `json:"deep_link,omitempty"`
}

// ErrInvalidTask là tác vụ sai hình dạng: không thử lại.
var ErrInvalidTask = errors.New("tác vụ gửi thông báo không hợp lệ")

var dedupPattern = regexp.MustCompile(`^[a-z][a-z0-9_]*:[^\s]{1,200}$`)

// ParseTask đọc và kiểm tác vụ; routingKey là khoá định tuyến (= kênh của hàng đợi).
func ParseTask(body []byte, routingKey string) (Task, error) {
	var t Task
	dec := json.NewDecoder(bytes.NewReader(body))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&t); err != nil {
		return Task{}, fmt.Errorf("%w: %s", ErrInvalidTask, golog.RedactString(err.Error()))
	}
	if err := t.validate(routingKey); err != nil {
		return Task{}, err
	}
	return t, nil
}

func (t Task) validate(routingKey string) error {
	var p []string
	if t.SchemaVersion != TaskSchemaVersion {
		p = append(p, fmt.Sprintf("schema_version %d chưa hỗ trợ", t.SchemaVersion))
	}
	if !dedupPattern.MatchString(t.DedupKey) || pii.Contains(t.DedupKey) {
		p = append(p, "dedup_key sai dạng hoặc chứa dữ liệu cá nhân")
	}
	if t.TemplateCode == "" || t.TemplateVersion < 0 {
		p = append(p, "thiếu template_code hoặc template_version âm")
	}
	if !slices.Contains(template.Channels, t.Channel) || t.Channel != routingKey {
		p = append(p, fmt.Sprintf("channel %q phải thuộc notification_channel và trùng khoá định tuyến %q", t.Channel, routingKey))
	}
	if (t.Recipient.Kind != "citizen" && t.Recipient.Kind != "officer") || uuid.Validate(t.Recipient.ID) != nil {
		p = append(p, "recipient phải có kind citizen hoặc officer và id dạng UUID")
	}
	if !channel.ValidAddress(t.Channel, t.Address) {
		p = append(p, "address sai dạng cho kênh (in_app không có address)")
	}
	if t.CaseID != nil && uuid.Validate(*t.CaseID) != nil {
		p = append(p, "case_id phải là UUID")
	}
	if t.DeepLink != nil {
		l := *t.DeepLink
		if !strings.HasPrefix(l, "/") || strings.HasPrefix(l, "//") || utf8.RuneCountInString(l) > 500 || pii.Contains(l) {
			p = append(p, "deep_link phải là đường dẫn tương đối trong sàn, không chứa dữ liệu cá nhân")
		}
	}
	for k, v := range t.Variables {
		if pii.Contains(v) {
			p = append(p, "biến "+k+" chứa dữ liệu cá nhân ngoài mẫu đã duyệt")
		}
	}
	if len(p) > 0 {
		return fmt.Errorf("%w: %s", ErrInvalidTask, strings.Join(p, "; "))
	}
	return nil
}

// StoredDedupKey là giá trị ghi vào notification.dedup_key.
func (t Task) StoredDedupKey() string {
	return t.DedupKey + ":" + t.Channel + ":" + t.Recipient.ID
}

// Publisher là phần rabbitmq.Publisher dùng để xếp tác vụ.
type Publisher interface {
	Publish(ctx context.Context, routingKey string, t rabbitmq.Task) error
}

// Enqueue phát tác vụ lên gddd.tasks với khoá định tuyến là kênh. messageID phải là UUID và
// ổn định cho cùng một tác vụ (khử trùng QT-E1 theo message_id).
func Enqueue(ctx context.Context, pub Publisher, messageID string, t Task) error {
	if err := t.validate(t.Channel); err != nil {
		return err
	}
	body, err := json.Marshal(t)
	if err != nil {
		return fmt.Errorf("mã hoá tác vụ: %w", err)
	}
	return pub.Publish(ctx, t.Channel, rabbitmq.Task{MessageID: messageID, Type: TaskType, Body: body})
}
