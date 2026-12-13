using Gddd.Errors;

namespace Identity.Application;

/// <summary>
/// Kiểm subject_scope của yêu cầu chủ thể dữ liệu (POST /me/privacy-requests, POST /me/deletion-request; task T2.C5,
/// đề xuất của tài liệu). Nhận <c>all</c> hoặc một code của identity.personal_data_field_catalog có
/// shown_to_subject = true; giá trị khác trả 400 VALIDATION_FAILED trường subject_scope. Không có enum ở CSDL vì danh
/// mục là bảng. Hai đường dẫn trên thuộc task T4.2 (docs/13); lớp này là điểm kiểm dùng chung cho task đó.
/// CẦN CHỐT: CC-178 — danh mục có đủ làm danh mục nhóm dữ liệu không, và một yêu cầu có nhắm nhiều nhóm cùng lúc không
/// (tạm: đúng một giá trị).
/// </summary>
public sealed class SubjectScopeValidator(IDirectoryQueries queries)
{
    /// <summary>Toàn bộ dữ liệu cá nhân sàn đang giữ về người gửi.</summary>
    public const string All = "all";

    /// <summary>Giá trị đã chuẩn hoá (bỏ khoảng trắng hai đầu); sai thì ném VALIDATION_FAILED.</summary>
    public async Task<string> ValidateAsync(string? subjectScope, CancellationToken cancellationToken)
    {
        var value = subjectScope?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            throw Invalid("required");
        }

        // CẦN CHỐT: CC-178
        if (value == All || await queries.IsSubjectVisibleDataFieldAsync(value, cancellationToken).ConfigureAwait(false))
        {
            return value;
        }

        throw Invalid("not_in_personal_data_field_catalog");
    }

    private static GdddException Invalid(string reason) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail("subject_scope", reason)]);
}
