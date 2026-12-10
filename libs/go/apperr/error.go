package apperr

import (
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"time"
)

// FieldDetail là một phần tử của mảng details (docs/04 mục 1.4).
type FieldDetail struct {
	Field string `json:"field"`
	Issue string `json:"issue"`
	Value any    `json:"value,omitempty"`
}

// Error là lỗi nghiệp vụ mang mã chương 04. Message luôn lấy từ bảng mã (QT-ER2), không
// ghép chuỗi kỹ thuật vào.
type Error struct {
	Code    Code
	Details []FieldDetail
	// Reason là nguyên văn lý do do cơ sở dữ liệu trả về (QT-ER1). Không tóm lược, không dịch.
	Reason string
	cause  error
}

// New tạo lỗi với mã cho trước. Mã ngoài bảng mục 1.5 thành INTERNAL_ERROR.
func New(code Code, opts ...Option) *Error {
	if !code.Known() {
		code = InternalError
	}
	e := &Error{Code: code}
	for _, opt := range opts {
		opt(e)
	}
	return e
}

// Option cấu hình Error khi tạo.
type Option func(*Error)

// WithDetails gắn lỗi theo trường.
func WithDetails(details ...FieldDetail) Option {
	return func(e *Error) { e.Details = append(append([]FieldDetail(nil), e.Details...), details...) }
}

// WithCause gắn lỗi gốc để ghi nhật ký kỹ thuật; không bao giờ trả ra client.
func WithCause(cause error) Option {
	return func(e *Error) { e.cause = cause }
}

// WithReason gắn nguyên văn lý do của cơ sở dữ liệu.
func WithReason(reason string) Option {
	return func(e *Error) { e.Reason = reason }
}

// FromDB dựng lỗi từ một trigger hoặc ràng buộc cơ sở dữ liệu. Theo QT-ER3: mã không thuộc
// nhóm chín mã ràng buộc cơ sở dữ liệu thì trả INTERNAL_ERROR kèm reason nguyên văn, không
// đoán một mã trong nhóm cho chắc.
func FromDB(code Code, reason string, cause error) *Error {
	if !code.IsDBConstraint() {
		code = InternalError
	}
	return New(code, WithReason(reason), WithCause(cause))
}

// Message trả câu hiển thị tiếng Việt của lỗi.
func (e *Error) Message() string { return e.Code.Message() }

func (e *Error) Error() string {
	if e.cause != nil {
		return fmt.Sprintf("%s: %v", e.Code, e.cause)
	}
	return string(e.Code)
}

// Unwrap trả lỗi gốc.
func (e *Error) Unwrap() error { return e.cause }

// Is so khớp theo mã: errors.Is(err, apperr.New(apperr.NotFound)).
func (e *Error) Is(target error) bool {
	var t *Error
	if errors.As(target, &t) {
		return t.Code == e.Code
	}
	return false
}

// As tìm *Error trong chuỗi lỗi.
func As(err error) (*Error, bool) {
	var e *Error
	if errors.As(err, &e) {
		return e, true
	}
	return nil, false
}

// CodeOf trả mã của lỗi; lỗi không mang mã là INTERNAL_ERROR.
func CodeOf(err error) Code {
	if e, ok := As(err); ok {
		return e.Code
	}
	return InternalError
}

// Body là thân phản hồi lỗi docs/04 mục 1.4.
type Body struct {
	Error BodyError `json:"error"`
}

// BodyError là đối tượng "error" trong thân phản hồi.
type BodyError struct {
	Code       Code          `json:"code"`
	Message    string        `json:"message"`
	Details    []FieldDetail `json:"details,omitempty"`
	RequestID  string        `json:"request_id"`
	OccurredAt string        `json:"occurred_at"`
	DocURL     string        `json:"doc_url,omitempty"`
	Reason     string        `json:"reason,omitempty"`
}

// displayZone là múi giờ hiển thị Asia/Ho_Chi_Minh. Việt Nam không đổi giờ theo mùa nên khi
// ảnh container thiếu tzdata thì dùng múi cố định +07:00 cho cùng kết quả.
var displayZone = func() *time.Location {
	if loc, err := time.LoadLocation("Asia/Ho_Chi_Minh"); err == nil {
		return loc
	}
	return time.FixedZone("ICT", 7*60*60)
}()

// ToBody dựng thân phản hồi. requestID bắt buộc có theo mục 1.4.
func (e *Error) ToBody(requestID string, now time.Time) Body {
	return Body{Error: BodyError{
		Code:       e.Code,
		Message:    e.Code.Message(),
		Details:    e.Details,
		RequestID:  requestID,
		OccurredAt: now.In(displayZone).Format(time.RFC3339),
		DocURL:     "/api/v1/errors/" + string(e.Code),
		Reason:     e.Reason,
	}}
}

// WriteHTTP ghi lỗi ra phản hồi HTTP theo mục 1.4. Lỗi không mang mã thành INTERNAL_ERROR,
// không lộ chuỗi kỹ thuật.
func WriteHTTP(w http.ResponseWriter, err error, requestID string) {
	e, ok := As(err)
	if !ok {
		e = New(InternalError, WithCause(err))
	}
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(e.Code.HTTPStatus())
	_ = json.NewEncoder(w).Encode(e.ToBody(requestID, time.Now()))
}
