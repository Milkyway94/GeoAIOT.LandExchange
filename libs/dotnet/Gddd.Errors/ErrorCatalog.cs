using System.Collections.Frozen;
using Grpc.Core;

namespace Gddd.Errors;

/// <summary>Thông tin của một mã lỗi: HTTP status theo docs/04 mục 1.5 và câu hiển thị mặc định.</summary>
/// <param name="Code">Mã lỗi.</param>
/// <param name="HttpStatus">HTTP status theo cột "HTTP" của bảng mục 1.5.</param>
/// <param name="GrpcStatus">gRPC status suy từ HTTP status (đề xuất của building block, xem <see cref="ErrorCatalog.ToGrpcStatus"/>).</param>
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
    /// Ánh xạ HTTP status sang gRPC status cho lời gọi nội bộ (đề xuất, theo bảng ánh xạ chuẩn của
    /// gRPC): 400 INVALID_ARGUMENT, 401 UNAUTHENTICATED, 403 PERMISSION_DENIED, 404 NOT_FOUND,
    /// 409 ABORTED, 422 FAILED_PRECONDITION, 429 RESOURCE_EXHAUSTED, 500 INTERNAL, 502 và 503 UNAVAILABLE.
    /// </summary>
    public static StatusCode ToGrpcStatus(int httpStatus) => httpStatus switch
    {
        400 => StatusCode.InvalidArgument,
        401 => StatusCode.Unauthenticated,
        403 => StatusCode.PermissionDenied,
        404 => StatusCode.NotFound,
        409 => StatusCode.Aborted,
        422 => StatusCode.FailedPrecondition,
        429 => StatusCode.ResourceExhausted,
        502 or 503 => StatusCode.Unavailable,
        _ => StatusCode.Internal,
    };

    private static FrozenDictionary<string, ErrorDefinition> Build()
    {
        var list = new List<ErrorDefinition>();

        void Add(string code, int http, string message, bool dbConstraint = false) =>
            list.Add(new ErrorDefinition(code, http, ToGrpcStatus(http), message, dbConstraint));

        Add(ErrorCodes.ValidationFailed, 400, "Dữ liệu đầu vào không hợp lệ.");
        Add(ErrorCodes.ValidationUnknownFilter, 400, "Tham số lọc không được hỗ trợ.");
        Add(ErrorCodes.ValidationSortNotAllowed, 400, "Không cho sắp xếp theo trường này.");
        Add(ErrorCodes.ValidationInvalidCursor, 400, "Con trỏ phân trang không hợp lệ.");
        Add(ErrorCodes.AuthRequired, 401, "Chưa đăng nhập hoặc phiên đăng nhập đã hết hạn.");
        Add(ErrorCodes.AuthTokenInvalid, 401, "Phiên đăng nhập không hợp lệ hoặc đã bị thu hồi.");
        Add(ErrorCodes.AuthPasswordPolicyViolation, 422, "Mật khẩu mới không đạt chính sách mật khẩu.");
        Add(ErrorCodes.AuthIdentityLevelInsufficient, 403, "Thao tác này cần tài khoản định danh điện tử VNeID mức 2.");
        Add(ErrorCodes.AuthSignatureRequired, 403, "Thao tác này cần chữ ký số cá nhân.");
        Add(ErrorCodes.PermissionDenied, 403, "Tài khoản không có quyền thực hiện thao tác này.");
        Add(ErrorCodes.DataScopeDenied, 403, "Đối tượng nằm ngoài địa bàn cán bộ phụ trách.");
        Add(ErrorCodes.IpNotAllowed, 403, "Địa chỉ mạng không thuộc dải mạng cơ quan được phép.");
        Add(ErrorCodes.CaseTypeNotAssigned, 403, "Hình thức giao dịch của hồ sơ không thuộc danh sách được giao cho tài khoản này.");
        Add(ErrorCodes.PublishSelfApprovalForbidden, 403, "Người phát hành không được là người soạn bản nháp.");
        Add(ErrorCodes.SessionRevokeReasonRequired, 422, "Cần nhập lý do buộc đăng xuất.");
        Add(ErrorCodes.ConsentRequired, 403, "Cần đồng ý xử lý dữ liệu cá nhân trước khi tiếp tục.");
        Add(ErrorCodes.NotFound, 404, "Không tìm thấy đối tượng.");
        Add(ErrorCodes.ConflictStaleVersion, 409, "Dữ liệu vừa được người khác cập nhật. Vui lòng tải lại.");
        Add(ErrorCodes.ConflictDuplicate, 409, "Dữ liệu bị trùng.");
        Add(ErrorCodes.IdempotencyKeyRequired, 400, "Thiếu khoá chống gửi lặp của yêu cầu.");
        Add(ErrorCodes.IdempotencyKeyReused, 409, "Khoá chống gửi lặp đã dùng cho một yêu cầu khác.");
        Add(ErrorCodes.CaseInvalidTransition, 422, "Hồ sơ đang ở trạng thái không cho phép thao tác này.");
        Add(ErrorCodes.CaseArticle55Failed, 422, "Còn điều kiện theo Điều 55 Luật Kinh doanh bất động sản chưa đạt.");
        Add(ErrorCodes.CaseRejectReasonRequired, 422, "Cần chọn lý do từ chối theo mẫu.");
        Add(ErrorCodes.CaseSupplementExpired, 422, "Đã quá hạn bổ sung hồ sơ.");
        Add(ErrorCodes.CaseTwoLevelApprovalRequired, 422, "Giá trị giao dịch vượt ngưỡng, cần lãnh đạo đơn vị duyệt thêm.");
        Add(ErrorCodes.CaseTypeIncompatible, 422, "Thửa đất đang có hồ sơ mở với hình thức giao dịch không tương thích.", true);
        Add(ErrorCodes.CasePartialScopeRequired, 422, "Cả hai hồ sơ trên cùng thửa phải là hồ sơ một phần thửa.", true);
        Add(ErrorCodes.CasePartialScopeUndefined, 422, "Cần nhập đủ diện tích và mô tả phần thửa đất.", true);
        Add(ErrorCodes.CasePartialAreaExceeded, 422, "Tổng diện tích các phần đang giao dịch vượt diện tích thửa đất.", true);
        Add(ErrorCodes.CaseLeaseTermExceedsLandTerm, 422, "Thời hạn cho thuê vượt thời hạn sử dụng đất còn lại.", true);
        Add(ErrorCodes.CaseInheritanceShareInvalid, 422, "Tổng phần nhận thừa kế của các bên chưa đúng.", true);
        Add(ErrorCodes.CasePartyRoleMissing, 422, "Hồ sơ còn thiếu bên tham gia bắt buộc.", true);
        Add(ErrorCodes.CaseTypeDetailMissing, 422, "Hồ sơ còn thiếu điều khoản bắt buộc theo hình thức giao dịch.", true);
        Add(ErrorCodes.CompatibilityMatrixNotLoaded, 500, "Hệ thống chưa được cấu hình đủ để xử lý yêu cầu. Vui lòng báo đơn vị vận hành.", true);
        Add(ErrorCodes.ParcelNotTradable, 422, "Thửa đất hiện không giao dịch được.");
        Add(ErrorCodes.ParcelDataLocked, 422, "Thửa đất đang tạm khoá do dữ liệu chưa khớp với hồ sơ địa chính.");
        Add(ErrorCodes.RestrictionActive, 422, "Thửa đất có văn bản ngăn chặn đang hiệu lực.");
        Add(ErrorCodes.PaymentAmountMismatch, 422, "Số tiền không khớp khoản phải nộp.");
        Add(ErrorCodes.PaymentAlreadySettled, 409, "Khoản này đã nộp và đã đối soát.");
        Add(ErrorCodes.EscrowDisputed, 422, "Tiền đặt cọc đang có tranh chấp và được giữ nguyên tại Kho bạc.");
        Add(ErrorCodes.ExportApprovalRequired, 422, "Kết xuất vượt 500 bản ghi, cần lãnh đạo phê duyệt.");
        Add(ErrorCodes.LedgerCutoverNotReady, 409, "Chưa đủ điều kiện đổi lớp sổ cái chính.");
        Add(ErrorCodes.ComplaintAppealWindowClosed, 422, "Đã quá 30 ngày kể từ ngày nhận quyết định.");
        Add(ErrorCodes.RateLimited, 429, "Bạn gửi yêu cầu quá nhanh. Vui lòng thử lại sau.");
        Add(ErrorCodes.IntegrationUnavailable, 502, "Hệ thống liên thông tạm thời không phản hồi. Vui lòng thử lại.");
        Add(ErrorCodes.IntegrationNotConnected, 503, "Hệ thống liên thông chưa kết nối. Vui lòng xử lý thủ công theo hướng dẫn.");
        Add(ErrorCodes.InternalError, 500, "Đã có lỗi không lường trước. Vui lòng báo lại kèm mã truy vết.");

        return list.ToFrozenDictionary(d => d.Code, StringComparer.Ordinal);
    }
}
