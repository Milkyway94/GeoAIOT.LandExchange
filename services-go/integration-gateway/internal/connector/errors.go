package connector

import (
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"time"

	"gddd-cantho/services-go/integration-gateway/internal/ilis"
)

// Error là lỗi của một thao tác sau khi đã hết thử lại (hoặc không được thử lại). Class theo docs/05 mục 5.9.
type Error struct {
	Endpoint    string
	Class       ilis.Class
	Operation   string
	HTTPStatus  int
	RetryAfter  time.Duration
	Attempts    int
	CircuitOpen bool
	Deadline    bool
	cause       error
}

func (e *Error) Error() string {
	msg := fmt.Sprintf("%s %s: nhóm lỗi %s", e.Endpoint, e.Operation, e.Class)
	if e.HTTPStatus != 0 {
		msg += fmt.Sprintf(", HTTP %d", e.HTTPStatus)
	}
	if e.CircuitOpen {
		msg += ", bộ ngắt mạch đang mở"
	}
	if e.cause != nil {
		msg += ": " + e.cause.Error()
	}
	return msg
}

func (e *Error) Unwrap() error { return e.cause }

// ClassOf trả nhóm lỗi; lỗi không phải *Error coi là transport.
func ClassOf(err error) ilis.Class {
	var e *Error
	if errors.As(err, &e) {
		return e.Class
	}
	return ilis.ClassTransport
}

// IsNotFound cho biết đối tác trả không có bản ghi.
func IsNotFound(err error) bool { return ClassOf(err) == ilis.ClassNotFound && err != nil }

// SchemaError là lỗi lược đồ phản hồi (nhóm contract).
func SchemaError(format string, args ...any) error {
	return fmt.Errorf("phản hồi sai lược đồ: "+format, args...)
}

// DecodeStrict đọc JSON không nhận trường lạ ở các struct đích có đánh dấu, dùng số nguyên cho tiền (số thực bị từ
// chối khi đích là int64) và time.Time RFC 3339 bắt buộc có múi giờ.
func DecodeStrict(body []byte, dst any) error {
	dec := json.NewDecoder(bytes.NewReader(body))
	if err := dec.Decode(dst); err != nil {
		return SchemaError("%v", err)
	}
	return nil
}

// PartnerError là vỏ lỗi đối tác {"error": {"code", "message"}} (đề xuất theo giả lập infra/mocks).
type PartnerError struct {
	Code    string `json:"code"`
	Message string `json:"message"`
}

// DecodePartnerError đọc mã lỗi đối tác; không đọc được thì Code rỗng.
func DecodePartnerError(body []byte) PartnerError {
	var w struct {
		Error PartnerError `json:"error"`
	}
	_ = json.Unmarshal(body, &w)
	return w.Error
}

// BusinessError là kết quả nghiệp vụ không thành công đối tác trả có chủ đích (409 trùng mã khác nội dung, 422 số tiền
// lệch...). Không phải lỗi kỹ thuật, không thử lại.
type BusinessError struct {
	Endpoint   string
	Operation  string
	HTTPStatus int
	Code       string
}

func (e *BusinessError) Error() string {
	return fmt.Sprintf("%s %s: đối tác từ chối (HTTP %d, mã %q)", e.Endpoint, e.Operation, e.HTTPStatus, e.Code)
}

// AsBusiness đọc *BusinessError trong chuỗi lỗi.
func AsBusiness(err error) (*BusinessError, bool) {
	var e *BusinessError
	ok := errors.As(err, &e)
	return e, ok
}

// Business dựng BusinessError từ phản hồi.
func (c *Client) Business(op string, r Response) error {
	return &BusinessError{Endpoint: c.opts.Endpoint, Operation: op, HTTPStatus: r.Status, Code: DecodePartnerError(r.Body).Code}
}

// RequireZone kiểm mốc thời gian có múi giờ (CLAUDE.md: mọi mốc thời gian lưu kèm múi giờ). time.Time đọc từ RFC 3339
// luôn có múi giờ; hàm này chặn giá trị rỗng.
func RequireZone(name string, t time.Time) error {
	if t.IsZero() {
		return SchemaError("thiếu %s", name)
	}
	return nil
}
