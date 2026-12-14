package grpcapi

// Phần chung của bốn dịch vụ gRPC đầu nối tài chính, thuế, công chứng (PaymentGatewayService, TreasuryService,
// TaxService, NotaryService; task T3.C1, đề xuất của tài liệu). Ánh xạ lỗi theo contracts/proto/LOI.md mục 6 và mục 7:
// không để DEADLINE_EXCEEDED lọt ra, bên gọi đọc ErrorInfo.metadata["integration_error_class"], đối tác từ chối có
// chủ đích là nhóm business (FAILED_PRECONDITION, không RetryInfo, không thử lại).

import (
	"context"
	"errors"
	"log/slog"
	"regexp"
	"strings"
	"time"

	"google.golang.org/genproto/googleapis/rpc/errdetails"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	"gddd-cantho/libs/go/apperr"
	commonv1 "gddd-cantho/libs/go/gen/proto/gddd/common/v1"
	"gddd-cantho/services-go/integration-gateway/internal/connector"
	"gddd-cantho/services-go/integration-gateway/internal/ilis"
	"gddd-cantho/services-go/integration-gateway/internal/notary"
)

// Khoá ErrorInfo.metadata của nhóm business (LOI.md mục 7).
const (
	MetadataPartnerReason = "partner_reason"
	classBusiness         = "business"
)

// partnerConflictCode là mã lỗi đối tác báo khoá idempotent đã dùng cho nội dung khác (giả lập infra/mocks,
// CẦN CHỐT: CC-15, CC-16, CC-17, CC-18 cho mã thật của từng đối tác).
const partnerConflictCode = "conflicting_request"

// PartnerBase là cấu hình chung của bốn dịch vụ.
type PartnerBase struct {
	// Endpoints đọc integration_endpoint.is_active (LOI.md mục 7: false thì INTEGRATION_NOT_CONNECTED).
	Endpoints EndpointReader
	// CallTimeout là thời hạn tối đa gọi đối tác khi bên gọi không đặt thời hạn (GDDD_<ĐỐI TÁC>_HTTP_TIMEOUT).
	CallTimeout time.Duration
	// DeadlineMargin như Server.DeadlineMargin. CẦN CHỐT: T1.7b-GRPC-DEADLINE-MARGIN.
	DeadlineMargin time.Duration
	Logger         *slog.Logger
	Now            func() time.Time
}

func (b PartnerBase) now() time.Time {
	if b.Now != nil {
		return b.Now()
	}
	return time.Now()
}

// begin kiểm đầu nối đang bật, đặt thời hạn gọi (LOI.md mục 6) và gắn mã hồ sơ vào ngữ cảnh để mọi dòng
// integration_call_log của lời gọi mang case_code (QT-IL8).
func (b PartnerBase) begin(ctx context.Context, endpoint, caseCode string) (context.Context, context.CancelFunc, error) {
	ep, err := b.Endpoints.Endpoint(ctx, endpoint)
	if err != nil {
		b.Logger.ErrorContext(ctx, "không đọc được trạng thái đầu nối", slog.String("endpoint", endpoint), slog.Any("err", err))
		return ctx, func() {}, storeUnavailable()
	}
	if !ep.IsActive {
		return ctx, func() {}, apperr.New(apperr.IntegrationNotConnected)
	}
	c, cancel, ok := boundDeadline(ctx, b.CallTimeout, b.DeadlineMargin)
	if !ok {
		return ctx, cancel, unavailableClass(ilis.ClassTransport, 0, true)
	}
	if caseCode != "" {
		c = connector.WithCaseCode(c, caseCode)
	}
	return c, cancel, nil
}

// mapPartnerErr ánh xạ lỗi bộ chuyển đổi đối tác sang gRPC (LOI.md mục 7).
func (b PartnerBase) mapPartnerErr(ctx context.Context, endpoint, op string, err error) error {
	if errors.Is(err, notary.ErrNotClear) {
		return invalid("restriction_recheck_result", "chỉ nhận clear")
	}
	if be, ok := connector.AsBusiness(err); ok {
		if be.Code == partnerConflictCode {
			return apperr.New(apperr.IdempotencyKeyReused, apperr.WithCause(err))
		}
		b.Logger.InfoContext(ctx, "đối tác từ chối có chủ đích", slog.String("endpoint", endpoint), slog.String("operation", op),
			slog.Int("http_status", be.HTTPStatus), slog.String("partner_reason", be.Code))
		return business(be.Code)
	}
	var ce *connector.Error
	if errors.As(err, &ce) {
		if ce.Class == ilis.ClassNotFound {
			return apperr.New(apperr.NotFound, apperr.WithCause(err))
		}
		b.Logger.WarnContext(ctx, "gọi đối tác lỗi", slog.String("endpoint", endpoint), slog.String("operation", op),
			slog.String("class", string(ce.Class)), slog.Any("err", err))
		return unavailableClass(ce.Class, ce.RetryAfter, ce.Deadline)
	}
	// Lỗi kiểm dạng phía sàn của bộ chuyển đổi (trước khi gọi): tầng gRPC đã kiểm trước nên hiếm khi tới đây.
	b.Logger.InfoContext(ctx, "bộ chuyển đổi từ chối yêu cầu", slog.String("endpoint", endpoint), slog.String("operation", op),
		slog.Any("err", err))
	return apperr.New(apperr.ValidationFailed, apperr.WithCause(err))
}

// partnerReasonPattern giới hạn partner_reason ở dạng mã (không mang dữ liệu cá nhân, LOI.md mục 7).
var partnerReasonPattern = regexp.MustCompile(`^[a-z][a-z0-9_]{0,63}$`)

// business dựng FAILED_PRECONDITION, ErrorInfo.reason INTEGRATION_UNAVAILABLE, integration_error_class = business,
// partner_reason là mã lý do của đối tác; không RetryInfo (LOI.md mục 7).
func business(partnerReason string) error {
	reason := strings.ToLower(strings.TrimSpace(partnerReason))
	if !partnerReasonPattern.MatchString(reason) {
		reason = "unspecified"
	}
	code := apperr.IntegrationUnavailable
	st := status.New(codes.FailedPrecondition, code.Message())
	withDetails, err := st.WithDetails(&errdetails.ErrorInfo{Reason: string(code), Domain: apperr.ErrorDomain,
		Metadata: map[string]string{MetadataErrorClass: classBusiness, MetadataPartnerReason: reason}})
	if err != nil {
		return st.Err()
	}
	return withDetails.Err()
}

// contractMismatch là phản hồi lệch yêu cầu phát hiện ở tầng gRPC: UNAVAILABLE, integration_error_class = contract.
func contractMismatch() error {
	return unavailableClass(ilis.ClassContract, 0, false)
}

func tsOrNil(t *time.Time) *timestamppb.Timestamp {
	if t == nil || t.IsZero() {
		return nil
	}
	return timestamppb.New(*t)
}

func optProto(s *string) *string {
	if s == nil || *s == "" {
		return nil
	}
	v := *s
	return &v
}

// calendarToTime đổi CalendarDate sang ngày (giờ Việt Nam không ảnh hưởng: chỉ dùng phần ngày).
func calendarToTime(d *commonv1.CalendarDate) (time.Time, bool) {
	if d == nil {
		return time.Time{}, false
	}
	t := time.Date(int(d.GetYear()), time.Month(d.GetMonth()), int(d.GetDay()), 0, 0, 0, 0, time.UTC)
	if t.Year() != int(d.GetYear()) || int(t.Month()) != int(d.GetMonth()) || t.Day() != int(d.GetDay()) {
		return time.Time{}, false
	}
	return t, true
}

// enumName đổi tên giá trị enum proto (CASE_TYPE_TRANSFER) sang giá trị Postgres (transfer); UNSPECIFIED là rỗng.
func enumName(name, prefix string) string {
	v := strings.ToLower(strings.TrimPrefix(name, prefix))
	if v == "unspecified" {
		return ""
	}
	return v
}

func required(field, v string) error {
	if strings.TrimSpace(v) == "" {
		return invalid(field, "bắt buộc")
	}
	return nil
}

// requireAll kiểm theo thứ tự các cặp (tên trường, giá trị) không rỗng.
func requireAll(kv ...string) error {
	for i := 0; i+1 < len(kv); i += 2 {
		if err := required(kv[i], kv[i+1]); err != nil {
			return err
		}
	}
	return nil
}
