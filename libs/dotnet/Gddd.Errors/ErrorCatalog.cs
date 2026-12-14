using System.Collections.Frozen;
using Grpc.Core;

namespace Gddd.Errors;

/// <summary>Thông tin của một mã lỗi: HTTP status theo docs/04 mục 1.5 và câu hiển thị mặc định.</summary>
/// <param name="Code">Mã lỗi.</param>
/// <param name="HttpStatus">HTTP status theo cột "HTTP" của bảng mục 1.5.</param>
/// <param name="GrpcStatus">gRPC status theo từng mã (contracts/proto/LOI.md mục 3, cùng bảng với libs/go apperr).</param>
/// <param name="DefaultMessage">Câu tiếng Việt hiển thị cho người dùng, ánh xạ một-một từ mã (QT-ER2). Không chứa tên bảng, tên cột.</param>
/// <param name="IsDatabaseConstraint">Thuộc nhóm chín mã ràng buộc cơ sở dữ liệu: bắt buộc có <c>reason</c> nguyên văn (QT-ER1).</param>
public sealed record ErrorDefinition(
    string Code,
    int HttpStatus,
    StatusCode GrpcStatus,
    string DefaultMessage,
    bool IsDatabaseConstraint);

/// <summary>Bảng mã lỗi docs/04 mục 1.5 kèm ánh xạ HTTP và gRPC.</summary>
public static class ErrorCatalog
{
    private static readonly FrozenDictionary<string, ErrorDefinition> Definitions = Build();

    /// <summary>Mọi mã lỗi đã khai báo.</summary>
    public static IReadOnlyCollection<ErrorDefinition> All => Definitions.Values;

    /// <summary>Chín mã nhóm ràng buộc cơ sở dữ liệu (docs/04 mục 1.5).</summary>
    public static IReadOnlySet<string> DatabaseConstraintCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ErrorCodes.CaseTypeIncompatible,
        ErrorCodes.CasePartialScopeRequired,
        ErrorCodes.CasePartialScopeUndefined,
        ErrorCodes.CasePartialAreaExceeded,
        ErrorCodes.CaseLeaseTermExceedsLandTerm,
        ErrorCodes.CaseInheritanceShareInvalid,
        ErrorCodes.CasePartyRoleMissing,
        ErrorCodes.CaseTypeDetailMissing,
        ErrorCodes.CompatibilityMatrixNotLoaded,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Tra định nghĩa của một mã; ném lỗi nếu mã không thuộc bảng mục 1.5.</summary>
    public static ErrorDefinition Get(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Definitions.TryGetValue(code, out var definition)
            ? definition
            : throw new ArgumentException($"Mã lỗi '{code}' không có trong docs/04 mục 1.5.", nameof(code));
    }

    /// <summary>Mã có thuộc bảng mục 1.5 không.</summary>
    public static bool IsKnown(string code) => code is not null && Definitions.ContainsKey(code);

    /// <summary>
    /// Mã chương 04 cho lỗi gRPC không mang <c>google.rpc.ErrorInfo</c> của sàn (lỗi vận chuyển, service
    /// ngoài khung). Hết hạn chờ hay không gọi được service nội bộ là INTERNAL_ERROR:
    /// INTEGRATION_UNAVAILABLE chỉ dành cho hệ thống ngoài (docs/04 mục 1.5). Theo contracts/proto/LOI.md
    /// mục 4, cùng bảng với libs/go (<c>apperr.codeFromGRPC</c>).
    /// </summary>
    public static string FromGrpcStatus(StatusCode status) => status switch
    {
        StatusCode.InvalidArgument => ErrorCodes.ValidationFailed,
        StatusCode.NotFound => ErrorCodes.NotFound,
        StatusCode.PermissionDenied => ErrorCodes.PermissionDenied,
        StatusCode.Unauthenticated => ErrorCodes.AuthRequired,
        StatusCode.AlreadyExists => ErrorCodes.ConflictDuplicate,
        StatusCode.Aborted => ErrorCodes.ConflictStaleVersion,
        StatusCode.ResourceExhausted => ErrorCodes.RateLimited,
        _ => ErrorCodes.InternalError,
    };

    private static FrozenDictionary<string, ErrorDefinition> Build()
    {
        var list = new List<ErrorDefinition>();

        void Add(string code, int http, StatusCode grpc, string message, bool dbConstraint = false) =>
            list.Add(new ErrorDefinition(code, http, grpc, message, dbConstraint));

        Add(ErrorCodes.ValidationFailed, 400, StatusCode.InvalidArgument, "Dữ liệu đầu vào không hợp lệ.");
        Add(ErrorCodes.ValidationUnknownFilter, 400, StatusCode.InvalidArgument, "Tham số lọc không được hỗ trợ.");
        Add(ErrorCodes.ValidationSortNotAllowed, 400, StatusCode.InvalidArgument, "Không cho phép sắp xếp theo trường này.");
        Add(ErrorCodes.ValidationInvalidCursor, 400, StatusCode.InvalidArgument, "Con trỏ phân trang không hợp lệ. Vui lòng tải lại từ trang đầu.");
        Add(ErrorCodes.AuthRequired, 401, StatusCode.Unauthenticated, "Chưa đăng nhập hoặc phiên đăng nhập đã hết hạn.");
        Add(ErrorCodes.AuthTokenInvalid, 401, StatusCode.Unauthenticated, "Phiên đăng nhập không hợp lệ. Vui lòng đăng nhập lại.");
        Add(ErrorCodes.AuthPasswordPolicyViolation, 422, StatusCode.InvalidArgument, "Mật khẩu mới chưa đạt chính sách độ mạnh hoặc trùng mật khẩu đã dùng.");
        Add(ErrorCodes.AuthIdentityLevelInsufficient, 403, StatusCode.PermissionDenied, "Thao tác này cần tài khoản định danh điện tử VNeID mức 2.");
        Add(ErrorCodes.AuthSignatureRequired, 403, StatusCode.PermissionDenied, "Thao tác này cần chữ ký số cá nhân.");
        Add(ErrorCodes.AuthSignatureInvalid, 403, StatusCode.PermissionDenied, "Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại.");
        Add(ErrorCodes.SignerCertificateNotRegistered, 422, StatusCode.FailedPrecondition, "Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.");
        Add(ErrorCodes.PermissionDenied, 403, StatusCode.PermissionDenied, "Tài khoản không có quyền thực hiện thao tác này.");
        Add(ErrorCodes.DataScopeDenied, 403, StatusCode.PermissionDenied, "Đối tượng nằm ngoài địa bàn cán bộ phụ trách.");
        Add(ErrorCodes.IpNotAllowed, 403, StatusCode.PermissionDenied, "Địa chỉ mạng không thuộc dải mạng cơ quan được phép.");
        Add(ErrorCodes.CaseTypeNotAssigned, 403, StatusCode.PermissionDenied, "Hình thức giao dịch của hồ sơ không thuộc danh sách được giao cho tài khoản này.");
        Add(ErrorCodes.PublishSelfApprovalForbidden, 403, StatusCode.PermissionDenied, "Người soạn bản nháp không được tự phát hành.");
        Add(ErrorCodes.SessionRevokeReasonRequired, 422, StatusCode.InvalidArgument, "Cần nhập lý do buộc đăng xuất.");
        Add(ErrorCodes.ConsentRequired, 403, StatusCode.FailedPrecondition, "Cần đồng ý xử lý dữ liệu cá nhân trước khi tiếp tục.");
        Add(ErrorCodes.PrivacyRequestInvalidTransition, 422, StatusCode.FailedPrecondition, "Yêu cầu về dữ liệu cá nhân không thực hiện được ở trạng thái hiện tại.");

        // CẦN CHỐT: LOI-410 — contracts/proto/LOI.md mục 3 chưa có dòng HTTP 410. Tạm FAILED_PRECONDITION theo tiêu chí
        // của mục 3 (trạng thái hệ thống không cho phép, gọi lại y nguyên vẫn lỗi); chờ contract-owner thêm dòng 410.
        Add(ErrorCodes.DocumentDestroyed, 410, StatusCode.FailedPrecondition, "Giấy tờ này đã được tiêu huỷ theo quyết định của cơ quan, không còn tải được.");
        Add(ErrorCodes.NotFound, 404, StatusCode.NotFound, "Không tìm thấy đối tượng.");
        Add(ErrorCodes.ConflictStaleVersion, 409, StatusCode.Aborted, "Dữ liệu vừa được người khác cập nhật. Vui lòng tải lại và xác nhận lại.");
        Add(ErrorCodes.ConflictDuplicate, 409, StatusCode.AlreadyExists, "Dữ liệu bị trùng.");
        Add(ErrorCodes.IdempotencyKeyRequired, 400, StatusCode.InvalidArgument, "Thiếu khoá chống gửi trùng của yêu cầu.");
        Add(ErrorCodes.IdempotencyKeyReused, 409, StatusCode.AlreadyExists, "Khoá chống gửi trùng đã dùng cho một yêu cầu khác.");
        Add(ErrorCodes.CaseInvalidTransition, 422, StatusCode.FailedPrecondition, "Hồ sơ đang ở trạng thái không cho phép thao tác này.");
        Add(ErrorCodes.CaseArticle55Failed, 422, StatusCode.FailedPrecondition, "Hồ sơ còn điều kiện theo Điều 55 Luật Kinh doanh bất động sản 2023 chưa đạt.");
        Add(ErrorCodes.CaseRejectReasonRequired, 422, StatusCode.InvalidArgument, "Cần chọn lý do từ chối theo mẫu.");
        Add(ErrorCodes.CaseSupplementExpired, 422, StatusCode.FailedPrecondition, "Đã quá hạn bổ sung hồ sơ; hồ sơ đã bị trả lại.");
        Add(ErrorCodes.CaseTwoLevelApprovalRequired, 422, StatusCode.FailedPrecondition, "Giá trị giao dịch vượt ngưỡng, cần lãnh đạo đơn vị duyệt thêm.");
        Add(ErrorCodes.CaseTypeIncompatible, 422, StatusCode.FailedPrecondition, "Thửa đất đang có hồ sơ mở với hình thức giao dịch không tương thích.", true);
        Add(ErrorCodes.CasePartialScopeRequired, 422, StatusCode.FailedPrecondition, "Cả hai hồ sơ trên thửa đất phải là hồ sơ một phần thửa đất.", true);
        Add(ErrorCodes.CasePartialScopeUndefined, 422, StatusCode.FailedPrecondition, "Cần nhập đủ diện tích và mô tả phần thửa đất.", true);
        Add(ErrorCodes.CasePartialAreaExceeded, 422, StatusCode.FailedPrecondition, "Tổng diện tích các phần đang giao dịch vượt diện tích thửa đất.", true);
        Add(ErrorCodes.CaseLeaseTermExceedsLandTerm, 422, StatusCode.FailedPrecondition, "Thời hạn cho thuê vượt thời hạn sử dụng đất còn lại.", true);
        Add(ErrorCodes.CaseInheritanceShareInvalid, 422, StatusCode.FailedPrecondition, "Tổng phần nhận thừa kế của các bên chưa đúng.", true);
        Add(ErrorCodes.CasePartyRoleMissing, 422, StatusCode.FailedPrecondition, "Hồ sơ còn thiếu bên tham gia bắt buộc theo hình thức giao dịch.", true);
        Add(ErrorCodes.CaseTypeDetailMissing, 422, StatusCode.FailedPrecondition, "Hồ sơ còn thiếu điều khoản bắt buộc theo hình thức giao dịch.", true);
        Add(ErrorCodes.CompatibilityMatrixNotLoaded, 500, StatusCode.Internal, "Hệ thống chưa sẵn sàng xử lý hình thức giao dịch này. Vui lòng báo đơn vị vận hành kèm mã truy vết.", true);
        Add(ErrorCodes.ParcelNotTradable, 422, StatusCode.FailedPrecondition, "Thửa đất hiện không đủ điều kiện giao dịch.");
        Add(ErrorCodes.ParcelDataLocked, 422, StatusCode.FailedPrecondition, "Thửa đất tạm khoá vì dữ liệu chưa khớp với cơ sở dữ liệu địa chính.");
        Add(ErrorCodes.RestrictionActive, 422, StatusCode.FailedPrecondition, "Thửa đất có văn bản ngăn chặn đang hiệu lực.");
        Add(ErrorCodes.RestrictionInvalidTransition, 422, StatusCode.FailedPrecondition, "Văn bản ngăn chặn đang ở trạng thái không cho phép thao tác này.");
        Add(ErrorCodes.PriceReferenceUnavailable, 422, StatusCode.FailedPrecondition, "Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.");
        Add(ErrorCodes.PaymentAmountMismatch, 422, StatusCode.FailedPrecondition, "Số tiền không khớp khoản phải nộp.");
        Add(ErrorCodes.PaymentAlreadySettled, 409, StatusCode.FailedPrecondition, "Khoản này đã nộp và đã đối soát.");
        Add(ErrorCodes.EscrowDisputed, 422, StatusCode.FailedPrecondition, "Tiền đặt cọc đang có tranh chấp và được giữ nguyên tại Kho bạc.");
        Add(ErrorCodes.ExportApprovalRequired, 422, StatusCode.FailedPrecondition, "Kết xuất vượt số bản ghi cho phép, cần lãnh đạo phê duyệt.");
        Add(ErrorCodes.LedgerCutoverNotReady, 409, StatusCode.FailedPrecondition, "Lớp sổ cái đích chưa đủ điều kiện chuyển đổi.");
        Add(ErrorCodes.LedgerRecordNotApplicable, 404, StatusCode.NotFound, "Bản ghi này không thuộc diện ghi mốc lên sổ cái.");
        Add(ErrorCodes.ComplaintAppealWindowClosed, 422, StatusCode.FailedPrecondition, "Đã quá thời hạn khiếu nại 30 ngày kể từ ngày nhận quyết định.");
        Add(ErrorCodes.RateLimited, 429, StatusCode.ResourceExhausted, "Yêu cầu quá nhiều trong thời gian ngắn. Vui lòng thử lại sau.");
        Add(ErrorCodes.IntegrationUnavailable, 502, StatusCode.Unavailable, "Hệ thống liên thông tạm thời không phản hồi. Vui lòng thử lại sau.");
        Add(ErrorCodes.IntegrationNotConnected, 503, StatusCode.FailedPrecondition, "Hệ thống liên thông chưa kết nối. Vui lòng xử lý thủ công theo hướng dẫn.");
        Add(ErrorCodes.InternalError, 500, StatusCode.Internal, "Đã có lỗi không lường trước. Vui lòng báo đơn vị vận hành kèm mã truy vết.");

        return list.ToFrozenDictionary(d => d.Code, StringComparer.Ordinal);
    }
}
