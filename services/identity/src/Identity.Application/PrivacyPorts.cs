using Identity.Domain;

namespace Identity.Application;

/// <summary>
/// Phạm vi đọc yêu cầu của chủ thể dữ liệu, áp ở tầng truy vấn (ràng buộc 10, docs/06 mục 2.7 dòng privacy.request.*).
/// </summary>
/// <param name="CityWide">Không lọc theo địa bàn.</param>
/// <param name="AdminUnitCodes">Yêu cầu có admin_unit_code thuộc các phường, xã này.</param>
/// <param name="AssignedOfficerId">Yêu cầu được phân công cho cán bộ này (luôn thấy, kể cả ngoài địa bàn).</param>
/// <param name="AssignedOnly">Chỉ yêu cầu được phân công cho <paramref name="AssignedOfficerId"/>.</param>
public sealed record PrivacyRequestScope(bool CityWide, IReadOnlyList<string> AdminUnitCodes, Guid AssignedOfficerId, bool AssignedOnly);

/// <summary>Bộ lọc danh sách yêu cầu (GET /admin/privacy-requests: lọc theo loại, trạng thái, hạn).</summary>
/// <param name="Types">request_type.</param>
/// <param name="Statuses">status.</param>
/// <param name="Overdue">true: đã qua due_at mà còn mở hoặc đã đánh dấu overdue; false: ngược lại.</param>
public sealed record PrivacyRequestFilter(
    IReadOnlyList<DataSubjectRequestType>? Types, IReadOnlyList<DataSubjectRequestStatus>? Statuses, bool? Overdue)
{
    /// <summary>Không lọc.</summary>
    public static PrivacyRequestFilter None { get; } = new(null, null, null);
}

/// <summary>Truy cập hai bảng data_subject_request, data_subject_request_action (cùng DbContext với IIdentityStore).</summary>
public interface IPrivacyRequestStore
{
    /// <summary>Yêu cầu theo id (được theo dõi thay đổi).</summary>
    Task<DataSubjectRequest?> FindAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>Yêu cầu của một công dân theo id (lọc chủ thể ở tầng truy vấn).</summary>
    Task<DataSubjectRequest?> FindOwnAsync(Guid citizenId, Guid requestId, CancellationToken cancellationToken);

    /// <summary>Yêu cầu còn mở cùng loại của công dân, mới nhất trước.</summary>
    Task<DataSubjectRequest?> FindOpenOwnAsync(Guid citizenId, DataSubjectRequestType type, CancellationToken cancellationToken);

    /// <summary>Yêu cầu của chính công dân, mới nhất trước.</summary>
    Task<(IReadOnlyList<DataSubjectRequest> Items, int Total)> ListOwnAsync(Guid citizenId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Danh sách cho cán bộ, đã lọc phạm vi ở tầng truy vấn; hạn gần nhất trước.</summary>
    Task<(IReadOnlyList<DataSubjectRequest> Items, int Total)> ListAsync(
        PrivacyRequestScope scope, PrivacyRequestFilter filter, DateTimeOffset now, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Yêu cầu còn mở cần xét nhắc hạn hoặc đánh dấu quá hạn (due_at trước <paramref name="horizon"/>).</summary>
    Task<IReadOnlyList<DataSubjectRequest>> OpenDueBeforeAsync(DateTimeOffset horizon, int limit, CancellationToken cancellationToken);

    /// <summary>Số thứ tự lớn nhất đã dùng trong năm của request_code (YC-CTDL-&lt;năm&gt;-&lt;số&gt;); 0 khi chưa có.</summary>
    Task<int> MaxSequenceAsync(int year, CancellationToken cancellationToken);

    /// <summary>Thêm yêu cầu.</summary>
    void Add(DataSubjectRequest request);

    /// <summary>Thêm một lần xử lý (bảng bất biến).</summary>
    void AddAction(DataSubjectRequestAction action);
}

/// <summary>
/// Công dân còn hồ sơ chưa kết thúc không: CaseAccessService.HasOpenCases của transaction-service (task T2.C2, đề xuất).
/// Không gọi được thì ném GdddException INTEGRATION_UNAVAILABLE.
/// </summary>
public interface IOpenCaseLookup
{
    /// <summary>true khi còn ít nhất một hồ sơ chưa kết thúc (lập hoặc là một bên).</summary>
    Task<bool> HasOpenCasesAsync(Guid citizenId, CancellationToken cancellationToken);
}
