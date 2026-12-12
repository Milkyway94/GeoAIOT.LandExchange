package apperr

import (
	"errors"
	"fmt"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
)

// ErrorDomain là ErrorInfo.domain khi mang mã lỗi chương 04 qua gRPC. Đề xuất của T1.3, thống
// nhất với Gddd.Errors (.NET) ở T1.2b: mã chương 04 nằm ở ErrorInfo.reason, lý do cơ sở dữ liệu
// (QT-ER1) ở ErrorInfo.metadata["db_reason"], lỗi theo trường ở BadRequest (field = trường,
// description = mã vấn đề). Bảng ánh xạ mã ↔ HTTP ↔ gRPC dùng chung hai thư viện:
// contracts/proto/LOI.md (kiểm ở grpcmap_test.go).
//
// CẦN CHỐT: T0.5-GO-MODULE — domain đi theo tên gốc module.
const ErrorDomain = "gddd-cantho"

const metadataDBReason = "db_reason"

// ToStatus chuyển lỗi thành gRPC status. Lỗi đã là status giữ nguyên; lỗi không mang mã thành
// INTERNAL_ERROR, chuỗi gốc không lộ ra bên gọi.
func ToStatus(err error) *status.Status {
	if err == nil {
		return status.New(codes.OK, "")
	}
	if e, ok := As(err); ok {
		return e.GRPCStatus()
	}
	if s, ok := status.FromError(err); ok && s.Code() != codes.Unknown {
		return s
	}
	return New(InternalError).GRPCStatus()
}

// GRPCStatus cho phép status.FromError nhận ra *Error trực tiếp.
func (e *Error) GRPCStatus() *status.Status {
	st := status.New(e.Code.GRPCCode(), e.Code.Message())
	info := &errdetails.ErrorInfo{Reason: string(e.Code), Domain: ErrorDomain}
	if e.Reason != "" {
		info.Metadata = map[string]string{metadataDBReason: e.Reason}
	}
	withInfo, err := st.WithDetails(info)
	if err != nil {
		return st
	}
	st = withInfo
	if len(e.Details) > 0 {
		br := &errdetails.BadRequest{}
		for _, d := range e.Details {
			br.FieldViolations = append(br.FieldViolations, &errdetails.BadRequest_FieldViolation{
				Field:       d.Field,
				Description: d.Issue,
			})
		}
		if withBR, err := st.WithDetails(br); err == nil {
			st = withBR
		}
	}
	return st
}

// FromStatus dựng lại *Error từ lỗi gRPC nhận được khi gọi service khác. Status mang
// ErrorInfo của sàn giữ nguyên mã; status khác ánh xạ theo mã gRPC.
func FromStatus(err error) *Error {
	if err == nil {
		return nil
	}
	if e, ok := As(err); ok {
		return e
	}
	st, ok := status.FromError(err)
	if !ok {
		return New(InternalError, WithCause(err))
	}
	cause := fmt.Errorf("grpc %s: %s", st.Code(), st.Message())
	for _, d := range st.Details() {
		info, ok := d.(*errdetails.ErrorInfo)
		if !ok || info.GetDomain() != ErrorDomain {
			continue
		}
		reason := info.GetMetadata()[metadataDBReason]
		code := Code(info.GetReason())
		// QT-ER1: mã nhóm ràng buộc cơ sở dữ liệu mà thiếu reason là lỗi của bên gửi; không giữ
		// mã đó (giống quy tắc của Gddd.Errors bên .NET), trả INTERNAL_ERROR.
		if code.IsDBConstraint() && reason == "" {
			code = InternalError
		}
		e := New(code, WithCause(cause), WithReason(reason))
		e.Details = fieldDetails(st)
		return e
	}
	return New(codeFromGRPC(st.Code()), WithCause(cause))
}

func fieldDetails(st *status.Status) []FieldDetail {
	var out []FieldDetail
	for _, d := range st.Details() {
		br, ok := d.(*errdetails.BadRequest)
		if !ok {
			continue
		}
		for _, v := range br.GetFieldViolations() {
			out = append(out, FieldDetail{Field: v.GetField(), Issue: v.GetDescription()})
		}
	}
	return out
}

// codeFromGRPC ánh xạ mã gRPC không kèm ErrorInfo của sàn. Hết hạn chờ hay không gọi được
// service nội bộ là INTERNAL_ERROR: INTEGRATION_UNAVAILABLE chỉ dành cho hệ thống ngoài.
func codeFromGRPC(c codes.Code) Code {
	switch c {
	case codes.InvalidArgument:
		return ValidationFailed
	case codes.NotFound:
		return NotFound
	case codes.PermissionDenied:
		return PermissionDenied
	case codes.Unauthenticated:
		return AuthRequired
	case codes.AlreadyExists:
		return ConflictDuplicate
	case codes.Aborted:
		return ConflictStaleVersion
	case codes.ResourceExhausted:
		return RateLimited
	default:
		return InternalError
	}
}

// IsGRPCCode cho biết err có mang mã gRPC c không.
func IsGRPCCode(err error, c codes.Code) bool {
	var e *Error
	if errors.As(err, &e) {
		return e.Code.GRPCCode() == c
	}
	return status.Code(err) == c
}
