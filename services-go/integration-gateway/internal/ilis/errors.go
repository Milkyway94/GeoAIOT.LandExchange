package ilis

import (
	"errors"
	"fmt"
	"time"
)

// Class là nhóm lỗi ở tầng adapter theo docs/05 mục 5.9. Lược đồ không có cột cho nhóm này;
// nhật ký gọi kết nối dùng ErrorClass (chk_icl_error_class) thay.
type Class string

// Nhóm lỗi docs/05 mục 5.9. data_conflict không sinh ở adapter mà ở bước so khớp; not_found là
// kết quả nghiệp vụ "iLIS không có bản ghi", không phải lỗi kỹ thuật.
const (
	ClassTransport Class = "transport"
	ClassRateLimit Class = "rate_limit"
	ClassAuth      Class = "auth"
	ClassContract  Class = "contract"
	ClassNotFound  Class = "not_found"
)

// Error là lỗi của một thao tác gọi iLIS sau khi đã hết thử lại (hoặc không được thử lại).
type Error struct {
	Class      Class
	Operation  string
	HTTPStatus int
	// RetryAfter là giá trị Retry-After của lần 429 cuối, 0 nếu không có.
	RetryAfter time.Duration
	Attempts   int
	// CircuitOpen cho biết lời gọi bị chặn vì bộ ngắt mạch đang mở.
	CircuitOpen bool
	// Deadline cho biết lời gọi dừng vì hết thời hạn của bên gọi.
	Deadline bool
	cause    error
}

func (e *Error) Error() string {
	msg := fmt.Sprintf("iLIS %s: nhóm lỗi %s", e.Operation, e.Class)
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

// AsError đọc *Error trong chuỗi lỗi.
func AsError(err error) (*Error, bool) {
	var e *Error
	ok := errors.As(err, &e)
	return e, ok
}

// ClassOf trả nhóm lỗi; lỗi không phải *Error coi là transport.
func ClassOf(err error) Class {
	if e, ok := AsError(err); ok {
		return e.Class
	}
	return ClassTransport
}

// IsNotFound cho biết iLIS trả không có bản ghi.
func IsNotFound(err error) bool {
	e, ok := AsError(err)
	return ok && e.Class == ClassNotFound
}

// callErrorClass ánh xạ nhóm lỗi sang integration_call_log.error_class (chk_icl_error_class).
func callErrorClass(c Class, timeout bool) string {
	switch c {
	case ClassTransport:
		if timeout {
			return "timeout"
		}
		return "unavailable"
	case ClassRateLimit:
		return "rate_limit"
	case ClassAuth:
		return "auth"
	case ClassContract:
		return "bad_request"
	case ClassNotFound:
		return ""
	}
	return "other"
}

// classifyStatus phân loại mã HTTP theo docs/05 mục 5.9.
func classifyStatus(status int) (Class, bool) {
	switch {
	case status >= 200 && status < 300:
		return "", true
	case status == 401 || status == 403:
		return ClassAuth, false
	case status == 429:
		return ClassRateLimit, false
	case status == 404:
		return ClassNotFound, false
	case status >= 500 || status == 408:
		return ClassTransport, false
	default:
		// 400, 409, 422... : đối tác không hiểu yêu cầu của sàn, coi như lệch hợp đồng API.
		return ClassContract, false
	}
}
