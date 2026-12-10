// Package requestid giữ mã truy vết X-Request-Id (docs/04 mục 1.8) trong context.
//
// Mã này đi cùng yêu cầu qua HTTP (header X-Request-Id), gRPC (metadata x-request-id),
// Kafka và RabbitMQ (header request_id), xuất hiện trong nhật ký kỹ thuật, trong phản hồi lỗi
// (docs/04 mục 1.4) và trong vỏ sự kiện (trường request_id).
package requestid

import (
	"context"
	"regexp"

	"github.com/google/uuid"
)

// HTTPHeader là tên header theo docs/04 mục 1.8.
const HTTPHeader = "X-Request-Id"

// MetadataKey là khoá metadata gRPC (chữ thường theo quy ước HTTP/2).
const MetadataKey = "x-request-id"

// MessageHeader là khoá header của thông điệp Kafka và RabbitMQ.
const MessageHeader = "request_id"

// maxLength giới hạn độ dài mã nhận từ bên ngoài để không đưa chuỗi tuỳ ý vào nhật ký.
const maxLength = 128

var validPattern = regexp.MustCompile(`^[A-Za-z0-9._:\-]+$`)

type ctxKey struct{}

// With trả context mới mang mã truy vết.
func With(ctx context.Context, id string) context.Context {
	return context.WithValue(ctx, ctxKey{}, id)
}

// From đọc mã truy vết; chuỗi rỗng khi không có.
func From(ctx context.Context) string {
	if ctx == nil {
		return ""
	}
	id, _ := ctx.Value(ctxKey{}).(string)
	return id
}

// New sinh mã truy vết mới (UUID v7, sắp được theo thời gian).
func New() string {
	id, err := uuid.NewV7()
	if err != nil {
		return uuid.NewString()
	}
	return id.String()
}

// Valid cho biết chuỗi nhận từ client có dùng lại được làm mã truy vết không. Chuỗi quá dài
// hoặc có ký tự ngoài tập cho phép bị bỏ, server sinh mã mới (chống chèn dòng vào nhật ký).
func Valid(id string) bool {
	return id != "" && len(id) <= maxLength && validPattern.MatchString(id)
}

// Ensure trả mã nhận được nếu hợp lệ, ngược lại sinh mã mới. Theo docs/04 mục 1.8: client
// tự sinh thì server dùng lại; không có thì server sinh.
func Ensure(incoming string) string {
	if Valid(incoming) {
		return incoming
	}
	return New()
}
