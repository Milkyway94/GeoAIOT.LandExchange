// Package dispatch xử lý tác vụ gửi thông báo trên RabbitMQ (exchange gddd.tasks, hàng đợi
// notification.dispatch.<kênh>, contracts/events/rabbitmq.yaml).
//
// Thân thông điệp kiểm theo contracts/events/tasks/notification.dispatch.v1.schema.json (task
// T2.C2, đề xuất của tài liệu) khi nhận và trước khi phát: sai schema là lỗi không thử lại, vào
// gddd.tasks.dlq ngay. Bản sao schema nhúng ở contract/ (Dockerfile chỉ chép thư mục service);
// kiểm thử TestEmbeddedSchemaMatchesContract đòi bản sao trùng từng byte với contracts/.
package dispatch

import (
	"bytes"
	"context"
	"embed"
	"encoding/json"
	"errors"
	"fmt"
	"strings"

	"github.com/santhosh-tekuri/jsonschema/v6"

	golog "gddd-cantho/libs/go/log"
	"gddd-cantho/libs/go/rabbitmq"
	"gddd-cantho/services-go/notification/internal/channel"
	"gddd-cantho/services-go/notification/internal/pii"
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
	// notification.dedup_key và notification_dedup_key là "<DedupKey>:<kênh>:<mã người nhận>",
	// để một sự kiện gửi được nhiều kênh, nhiều người mà mỗi cặp chỉ một lần. CẦN CHỐT:
	// T2.4-DEDUP-SCOPE.
	DedupKey     string `json:"dedup_key"`
	TemplateCode string `json:"template_code"`
	// TemplateVersion = 0: phiên bản đang phát hành tại thời điểm xử lý.
	TemplateVersion int       `json:"template_version,omitempty"`
	Channel         string    `json:"channel"`
	Recipient       Recipient `json:"recipient"`
	// Address là số điện thoại (zalo, sms) hoặc thư điện tử (email); rỗng với in_app. Lấy từ
	// GetCitizenContactPreferences theo lựa chọn kênh của công dân; notification-service không
	// lưu địa chỉ. CẦN CHỐT: T2.4-RECIPIENT-CONTACT (CC-154).
	Address   string            `json:"address,omitempty"`
	Variables map[string]string `json:"variables"`
	CaseID    *string           `json:"case_id,omitempty"`
	DeepLink  *string           `json:"deep_link,omitempty"`
}

// ErrInvalidTask là tác vụ sai hình dạng: không thử lại.
var ErrInvalidTask = errors.New("tác vụ gửi thông báo không hợp lệ")

//go:embed contract
var contractFS embed.FS

// Đường dẫn schema trong contract/, giữ đúng cấu trúc contracts/events để $ref tương đối khớp.
const (
	SchemaFile      = "contract/tasks/notification.dispatch.v1.schema.json"
	TypesSchemaFile = "contract/common/types.v1.schema.json"
	schemaBase      = "file:///contracts/events/"
)

var taskSchema = mustCompileSchema()

func mustCompileSchema() *jsonschema.Schema {
	c := jsonschema.NewCompiler()
	for _, f := range []string{SchemaFile, TypesSchemaFile} {
		raw, err := contractFS.ReadFile(f)
		if err != nil {
			panic(err)
		}
		doc, err := jsonschema.UnmarshalJSON(bytes.NewReader(raw))
		if err != nil {
			panic(err)
		}
		if err := c.AddResource(schemaBase+strings.TrimPrefix(f, "contract/"), doc); err != nil {
			panic(err)
		}
	}
	return c.MustCompile(schemaBase + strings.TrimPrefix(SchemaFile, "contract/"))
}

// ValidateSchema kiểm thân thông điệp theo notification.dispatch.v1. Thông điệp lỗi không chứa
// giá trị (chỉ vị trí và từ khoá) để không lộ address vào nhật ký.
func ValidateSchema(body []byte) error {
	doc, err := jsonschema.UnmarshalJSON(bytes.NewReader(body))
	if err != nil {
		return fmt.Errorf("%w: không phải JSON", ErrInvalidTask)
	}
	if err := taskSchema.Validate(doc); err != nil {
		var ve *jsonschema.ValidationError
		if errors.As(err, &ve) {
			return fmt.Errorf("%w: sai schema notification.dispatch.v1 tại %s", ErrInvalidTask, schemaLocations(ve))
		}
		return fmt.Errorf("%w: sai schema notification.dispatch.v1", ErrInvalidTask)
	}
	return nil
}

// schemaLocations gom vị trí lỗi lá (JSON pointer trong thông điệp), không gom giá trị.
func schemaLocations(ve *jsonschema.ValidationError) string {
	var locs []string
	var walk func(e *jsonschema.ValidationError)
	walk = func(e *jsonschema.ValidationError) {
		if len(e.Causes) == 0 {
			locs = append(locs, "/"+strings.Join(e.InstanceLocation, "/"))
			return
		}
		for _, c := range e.Causes {
			walk(c)
		}
	}
	walk(ve)
	if len(locs) > 5 {
		locs = locs[:5]
	}
	return strings.Join(locs, ", ")
}

// ParseTask kiểm thân thông điệp theo schema, đọc, rồi kiểm phần schema không diễn đạt được;
// routingKey là khoá định tuyến (= kênh của hàng đợi).
func ParseTask(body []byte, routingKey string) (Task, error) {
	if err := ValidateSchema(body); err != nil {
		return Task{}, err
	}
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

// validate kiểm những điều schema không diễn đạt: kênh trùng khoá định tuyến, dạng địa chỉ theo
// kênh, không dữ liệu cá nhân trong dedup_key, deep_link, biến thay thế (QT-E3).
func (t Task) validate(routingKey string) error {
	var p []string
	if t.Channel != routingKey {
		p = append(p, fmt.Sprintf("channel %q phải trùng khoá định tuyến %q", t.Channel, routingKey))
	}
	if pii.Contains(t.DedupKey) {
		p = append(p, "dedup_key chứa dữ liệu cá nhân")
	}
	if !channel.ValidAddress(t.Channel, t.Address) {
		p = append(p, "address sai dạng cho kênh (in_app không có address)")
	}
	if t.DeepLink != nil && pii.Contains(*t.DeepLink) {
		p = append(p, "deep_link chứa dữ liệu cá nhân")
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
	body, err := json.Marshal(t)
	if err != nil {
		return fmt.Errorf("mã hoá tác vụ: %w", err)
	}
	if _, err := ParseTask(body, t.Channel); err != nil {
		return err
	}
	return pub.Publish(ctx, t.Channel, rabbitmq.Task{MessageID: messageID, Type: TaskType, Body: body})
}
