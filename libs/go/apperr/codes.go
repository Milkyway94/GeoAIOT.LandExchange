// Package apperr chứa bảng mã lỗi docs/04-api.md mục 1.5, định dạng lỗi mục 1.4, và ánh xạ
// mã lỗi sang mã trạng thái gRPC.
//
// Tên gói là apperr, không phải errors, để không che gói errors của thư viện chuẩn.
package apperr

import (
	"net/http"

	"google.golang.org/grpc/codes"
)

// Code là mã lỗi máy đọc được. Client phân nhánh theo mã này, không theo message.
type Code string

// Mã lỗi theo docs/04 mục 1.5. Bảy mã của luồng đăng nhập cán bộ bằng mật khẩu đã bỏ theo
// D-08 nên không có ở đây.
const (
	ValidationFailed                Code = "VALIDATION_FAILED"
	ValidationUnknownFilter         Code = "VALIDATION_UNKNOWN_FILTER"
	ValidationSortNotAllowed        Code = "VALIDATION_SORT_NOT_ALLOWED"
	ValidationInvalidCursor         Code = "VALIDATION_INVALID_CURSOR"
	AuthRequired                    Code = "AUTH_REQUIRED"
	AuthTokenInvalid                Code = "AUTH_TOKEN_INVALID"
	AuthPasswordPolicyViolation     Code = "AUTH_PASSWORD_POLICY_VIOLATION"
	AuthIdentityLevelInsufficient   Code = "AUTH_IDENTITY_LEVEL_INSUFFICIENT"
	AuthSignatureRequired           Code = "AUTH_SIGNATURE_REQUIRED"
	AuthSignatureInvalid            Code = "AUTH_SIGNATURE_INVALID"
	SignerCertificateNotRegistered  Code = "SIGNER_CERTIFICATE_NOT_REGISTERED"
	PermissionDenied                Code = "PERMISSION_DENIED"
	DataScopeDenied                 Code = "DATA_SCOPE_DENIED"
	IPNotAllowed                    Code = "IP_NOT_ALLOWED"
	CaseTypeNotAssigned             Code = "CASE_TYPE_NOT_ASSIGNED"
	PublishSelfApprovalForbidden    Code = "PUBLISH_SELF_APPROVAL_FORBIDDEN"
	SessionRevokeReasonRequired     Code = "SESSION_REVOKE_REASON_REQUIRED"
	ConsentRequired                 Code = "CONSENT_REQUIRED"
	PrivacyRequestInvalidTransition Code = "PRIVACY_REQUEST_INVALID_TRANSITION"
	DocumentDestroyed               Code = "DOCUMENT_DESTROYED"
	NotFound                        Code = "NOT_FOUND"
	ConflictStaleVersion            Code = "CONFLICT_STALE_VERSION"
	ConflictDuplicate               Code = "CONFLICT_DUPLICATE"
	IdempotencyKeyRequired          Code = "IDEMPOTENCY_KEY_REQUIRED"
	IdempotencyKeyReused            Code = "IDEMPOTENCY_KEY_REUSED"
	CaseInvalidTransition           Code = "CASE_INVALID_TRANSITION"
	CaseArticle55Failed             Code = "CASE_ARTICLE55_FAILED"
	CaseRejectReasonRequired        Code = "CASE_REJECT_REASON_REQUIRED"
	CaseSupplementExpired           Code = "CASE_SUPPLEMENT_EXPIRED"
	CaseTwoLevelApprovalRequired    Code = "CASE_TWO_LEVEL_APPROVAL_REQUIRED"
	CaseTypeIncompatible            Code = "CASE_TYPE_INCOMPATIBLE"
	CasePartialScopeRequired        Code = "CASE_PARTIAL_SCOPE_REQUIRED"
	CasePartialScopeUndefined       Code = "CASE_PARTIAL_SCOPE_UNDEFINED"
	CasePartialAreaExceeded         Code = "CASE_PARTIAL_AREA_EXCEEDED"
	CaseLeaseTermExceedsLandTerm    Code = "CASE_LEASE_TERM_EXCEEDS_LAND_TERM"
	CaseInheritanceShareInvalid     Code = "CASE_INHERITANCE_SHARE_INVALID"
	CasePartyRoleMissing            Code = "CASE_PARTY_ROLE_MISSING"
	CaseTypeDetailMissing           Code = "CASE_TYPE_DETAIL_MISSING"
	CompatibilityMatrixNotLoaded    Code = "COMPATIBILITY_MATRIX_NOT_LOADED"
	ParcelNotTradable               Code = "PARCEL_NOT_TRADABLE"
	ParcelDataLocked                Code = "PARCEL_DATA_LOCKED"
	RestrictionActive               Code = "RESTRICTION_ACTIVE"
	RestrictionInvalidTransition    Code = "RESTRICTION_INVALID_TRANSITION"
	PriceReferenceUnavailable       Code = "PRICE_REFERENCE_UNAVAILABLE"
	PaymentAmountMismatch           Code = "PAYMENT_AMOUNT_MISMATCH"
	PaymentAlreadySettled           Code = "PAYMENT_ALREADY_SETTLED"
	EscrowDisputed                  Code = "ESCROW_DISPUTED"
	ExportApprovalRequired          Code = "EXPORT_APPROVAL_REQUIRED"
	LedgerCutoverNotReady           Code = "LEDGER_CUTOVER_NOT_READY"
	LedgerRecordNotApplicable       Code = "LEDGER_RECORD_NOT_APPLICABLE"
	ComplaintAppealWindowClosed     Code = "COMPLAINT_APPEAL_WINDOW_CLOSED"
	RateLimited                     Code = "RATE_LIMITED"
	IntegrationUnavailable          Code = "INTEGRATION_UNAVAILABLE"
	IntegrationNotConnected         Code = "INTEGRATION_NOT_CONNECTED"
	InternalError                   Code = "INTERNAL_ERROR"
)

// spec là một dòng của bảng mã lỗi.
type spec struct {
	// httpStatus lấy đúng cột HTTP của docs/04 mục 1.5.
	httpStatus int
	// grpcCode là đề xuất của task T1.3: contracts/proto chưa quy định cách mang mã lỗi
	// chương 04 qua gRPC. Xem ghi chú "Cần sửa hợp đồng" trong báo cáo T1.3.
	grpcCode codes.Code
	// message là câu tiếng Việt hiển thị cho người dùng, ánh xạ một-một từ mã (QT-ER2).
	message string
	// dbConstraint đánh dấu chín mã thuộc nhóm "ràng buộc cơ sở dữ liệu": bắt buộc có reason.
	dbConstraint bool
}

var table = map[Code]spec{
	ValidationFailed:                {http.StatusBadRequest, codes.InvalidArgument, "Dữ liệu đầu vào không hợp lệ.", false},
	ValidationUnknownFilter:         {http.StatusBadRequest, codes.InvalidArgument, "Tham số lọc không được hỗ trợ.", false},
	ValidationSortNotAllowed:        {http.StatusBadRequest, codes.InvalidArgument, "Không cho phép sắp xếp theo trường này.", false},
	ValidationInvalidCursor:         {http.StatusBadRequest, codes.InvalidArgument, "Con trỏ phân trang không hợp lệ. Vui lòng tải lại từ trang đầu.", false},
	AuthRequired:                    {http.StatusUnauthorized, codes.Unauthenticated, "Chưa đăng nhập hoặc phiên đăng nhập đã hết hạn.", false},
	AuthTokenInvalid:                {http.StatusUnauthorized, codes.Unauthenticated, "Phiên đăng nhập không hợp lệ. Vui lòng đăng nhập lại.", false},
	AuthPasswordPolicyViolation:     {http.StatusUnprocessableEntity, codes.InvalidArgument, "Mật khẩu mới chưa đạt chính sách độ mạnh hoặc trùng mật khẩu đã dùng.", false},
	AuthIdentityLevelInsufficient:   {http.StatusForbidden, codes.PermissionDenied, "Thao tác này cần tài khoản định danh điện tử VNeID mức 2.", false},
	AuthSignatureRequired:           {http.StatusForbidden, codes.PermissionDenied, "Thao tác này cần chữ ký số cá nhân.", false},
	AuthSignatureInvalid:            {http.StatusForbidden, codes.PermissionDenied, "Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại.", false},
	SignerCertificateNotRegistered:  {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.", false},
	PermissionDenied:                {http.StatusForbidden, codes.PermissionDenied, "Tài khoản không có quyền thực hiện thao tác này.", false},
	DataScopeDenied:                 {http.StatusForbidden, codes.PermissionDenied, "Đối tượng nằm ngoài địa bàn cán bộ phụ trách.", false},
	IPNotAllowed:                    {http.StatusForbidden, codes.PermissionDenied, "Địa chỉ mạng không thuộc dải mạng cơ quan được phép.", false},
	CaseTypeNotAssigned:             {http.StatusForbidden, codes.PermissionDenied, "Hình thức giao dịch của hồ sơ không thuộc danh sách được giao cho tài khoản này.", false},
	PublishSelfApprovalForbidden:    {http.StatusForbidden, codes.PermissionDenied, "Người soạn bản nháp không được tự phát hành.", false},
	SessionRevokeReasonRequired:     {http.StatusUnprocessableEntity, codes.InvalidArgument, "Cần nhập lý do buộc đăng xuất.", false},
	ConsentRequired:                 {http.StatusForbidden, codes.FailedPrecondition, "Cần đồng ý xử lý dữ liệu cá nhân trước khi tiếp tục.", false},
	PrivacyRequestInvalidTransition: {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Yêu cầu về dữ liệu cá nhân không thực hiện được ở trạng thái hiện tại.", false},
	// CẦN CHỐT: LOI-410 — contracts/proto/LOI.md mục 3 chưa có dòng HTTP 410. Tạm FAILED_PRECONDITION theo
	// tiêu chí mục 3 (trạng thái không cho phép, gọi lại y nguyên vẫn lỗi); chờ contract-owner thêm dòng 410.
	DocumentDestroyed:            {http.StatusGone, codes.FailedPrecondition, "Giấy tờ này đã được tiêu huỷ theo quyết định của cơ quan, không còn tải được.", false},
	NotFound:                     {http.StatusNotFound, codes.NotFound, "Không tìm thấy đối tượng.", false},
	ConflictStaleVersion:         {http.StatusConflict, codes.Aborted, "Dữ liệu vừa được người khác cập nhật. Vui lòng tải lại và xác nhận lại.", false},
	ConflictDuplicate:            {http.StatusConflict, codes.AlreadyExists, "Dữ liệu bị trùng.", false},
	IdempotencyKeyRequired:       {http.StatusBadRequest, codes.InvalidArgument, "Thiếu khoá chống gửi trùng của yêu cầu.", false},
	IdempotencyKeyReused:         {http.StatusConflict, codes.AlreadyExists, "Khoá chống gửi trùng đã dùng cho một yêu cầu khác.", false},
	CaseInvalidTransition:        {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Hồ sơ đang ở trạng thái không cho phép thao tác này.", false},
	CaseArticle55Failed:          {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Hồ sơ còn điều kiện theo Điều 55 Luật Kinh doanh bất động sản 2023 chưa đạt.", false},
	CaseRejectReasonRequired:     {http.StatusUnprocessableEntity, codes.InvalidArgument, "Cần chọn lý do từ chối theo mẫu.", false},
	CaseSupplementExpired:        {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Đã quá hạn bổ sung hồ sơ; hồ sơ đã bị trả lại.", false},
	CaseTwoLevelApprovalRequired: {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Giá trị giao dịch vượt ngưỡng, cần lãnh đạo đơn vị duyệt thêm.", false},
	CaseTypeIncompatible:         {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Thửa đất đang có hồ sơ mở với hình thức giao dịch không tương thích.", true},
	CasePartialScopeRequired:     {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Cả hai hồ sơ trên thửa đất phải là hồ sơ một phần thửa đất.", true},
	CasePartialScopeUndefined:    {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Cần nhập đủ diện tích và mô tả phần thửa đất.", true},
	CasePartialAreaExceeded:      {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Tổng diện tích các phần đang giao dịch vượt diện tích thửa đất.", true},
	CaseLeaseTermExceedsLandTerm: {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Thời hạn cho thuê vượt thời hạn sử dụng đất còn lại.", true},
	CaseInheritanceShareInvalid:  {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Tổng phần nhận thừa kế của các bên chưa đúng.", true},
	CasePartyRoleMissing:         {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Hồ sơ còn thiếu bên tham gia bắt buộc theo hình thức giao dịch.", true},
	CaseTypeDetailMissing:        {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Hồ sơ còn thiếu điều khoản bắt buộc theo hình thức giao dịch.", true},
	CompatibilityMatrixNotLoaded: {http.StatusInternalServerError, codes.Internal, "Hệ thống chưa sẵn sàng xử lý hình thức giao dịch này. Vui lòng báo đơn vị vận hành kèm mã truy vết.", true},
	ParcelNotTradable:            {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Thửa đất hiện không đủ điều kiện giao dịch.", false},
	ParcelDataLocked:             {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Thửa đất tạm khoá vì dữ liệu chưa khớp với cơ sở dữ liệu địa chính.", false},
	RestrictionActive:            {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Thửa đất có văn bản ngăn chặn đang hiệu lực.", false},
	RestrictionInvalidTransition: {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Văn bản ngăn chặn đang ở trạng thái không cho phép thao tác này.", false},
	PriceReferenceUnavailable:    {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.", false},
	PaymentAmountMismatch:        {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Số tiền không khớp khoản phải nộp.", false},
	PaymentAlreadySettled:        {http.StatusConflict, codes.FailedPrecondition, "Khoản này đã nộp và đã đối soát.", false},
	EscrowDisputed:               {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Tiền đặt cọc đang có tranh chấp và được giữ nguyên tại Kho bạc.", false},
	ExportApprovalRequired:       {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Kết xuất vượt số bản ghi cho phép, cần lãnh đạo phê duyệt.", false},
	LedgerCutoverNotReady:        {http.StatusConflict, codes.FailedPrecondition, "Lớp sổ cái đích chưa đủ điều kiện chuyển đổi.", false},
	LedgerRecordNotApplicable:    {http.StatusNotFound, codes.NotFound, "Bản ghi này không thuộc diện ghi mốc lên sổ cái.", false},
	ComplaintAppealWindowClosed:  {http.StatusUnprocessableEntity, codes.FailedPrecondition, "Đã quá thời hạn khiếu nại 30 ngày kể từ ngày nhận quyết định.", false},
	RateLimited:                  {http.StatusTooManyRequests, codes.ResourceExhausted, "Yêu cầu quá nhiều trong thời gian ngắn. Vui lòng thử lại sau.", false},
	IntegrationUnavailable:       {http.StatusBadGateway, codes.Unavailable, "Hệ thống liên thông tạm thời không phản hồi. Vui lòng thử lại sau.", false},
	IntegrationNotConnected:      {http.StatusServiceUnavailable, codes.FailedPrecondition, "Hệ thống liên thông chưa kết nối. Vui lòng xử lý thủ công theo hướng dẫn.", false},
	InternalError:                {http.StatusInternalServerError, codes.Internal, "Đã có lỗi không lường trước. Vui lòng báo đơn vị vận hành kèm mã truy vết.", false},
}

// Known cho biết mã có trong bảng mục 1.5 không.
func (c Code) Known() bool {
	_, ok := table[c]
	return ok
}

func (c Code) spec() spec {
	if s, ok := table[c]; ok {
		return s
	}
	return table[InternalError]
}

// HTTPStatus trả mã HTTP theo docs/04 mục 1.5; mã lạ trả 500.
func (c Code) HTTPStatus() int { return c.spec().httpStatus }

// GRPCCode trả mã trạng thái gRPC tương ứng (đề xuất, xem chú thích ở spec.grpcCode).
func (c Code) GRPCCode() codes.Code { return c.spec().grpcCode }

// Message trả câu tiếng Việt cố định của mã (QT-ER2).
func (c Code) Message() string { return c.spec().message }

// IsDBConstraint cho biết mã thuộc nhóm chín mã ràng buộc cơ sở dữ liệu (QT-ER1).
func (c Code) IsDBConstraint() bool { return c.spec().dbConstraint }

// All trả mọi mã trong bảng (thứ tự không xác định).
func All() []Code {
	out := make([]Code, 0, len(table))
	for c := range table {
		out = append(out, c)
	}
	return out
}
