using Gddd.Errors;
using Identity.Domain;

namespace Identity.Application;

/// <summary>
/// Chủ thể dữ liệu của yêu cầu, chỉ trả ở /admin/privacy-requests** (A-17, docs/04 QT-PR14). Số định danh luôn ở dạng
/// đã che lưu sẵn (citizen.national_id_masked, organization.tax_code_masked); không bao giờ có số đầy đủ.
/// </summary>
/// <param name="FullName">citizen.full_name hoặc organization.name.</param>
/// <param name="NationalIdMasked">Số định danh hoặc mã số thuế đã che.</param>
public sealed record PrivacySubject(string? FullName, string? NationalIdMasked);

/// <summary>
/// Dựng <see cref="PrivacyRequestView"/> cho công dân và cán bộ. related_case_code lấy bằng gRPC
/// CaseAccessService.GetCaseAccessContext lúc đọc (không lưu cột); không gọi được thì null, related_case_id vẫn có
/// (QT-PR14). Phần của cán bộ thêm cán bộ được phân công và chủ thể dữ liệu.
/// </summary>
public sealed class PrivacyRequestViewFactory(
    IIdentityStore store, ICaseReferenceLookup cases, ISystemSettings settings, TimeProvider time)
{
    /// <summary>Thời điểm tính is_overdue.</summary>
    public DateTimeOffset Now() => time.GetUtcNow();

    /// <summary>Bản xem của công dân: không có cán bộ được phân công, không có khối chủ thể.</summary>
    public async Task<IReadOnlyList<PrivacyRequestView>> ForCitizenAsync(IReadOnlyList<DataSubjectRequest> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var reminder = await settings.PrivacyRequestReminderHoursAsync(cancellationToken).ConfigureAwait(false);
        var codes = await CaseCodesAsync(items, cancellationToken).ConfigureAwait(false);
        var now = Now();
        return [.. items.Select(r => new PrivacyRequestView(r, reminder, null, now, CodeOf(codes, r)))];
    }

    /// <summary>Bản xem của cán bộ (privacy.request.list hoặc privacy.request.handle).</summary>
    public async Task<IReadOnlyList<PrivacyRequestView>> ForOfficerAsync(
        IReadOnlyList<DataSubjectRequest> items, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var reminder = await settings.PrivacyRequestReminderHoursAsync(cancellationToken).ConfigureAwait(false);
        var codes = await CaseCodesAsync(items, cancellationToken).ConfigureAwait(false);
        var officers = new Dictionary<Guid, AssignedOfficerName?>();
        foreach (var id in items.Select(i => i.AssignedOfficerId).OfType<Guid>().Distinct())
        {
            officers[id] = await store.FindOfficerAsync(id, cancellationToken).ConfigureAwait(false) is { } o
                ? new AssignedOfficerName(o.Id, o.FullName, o.UnitName)
                : null;
        }

        var views = new List<PrivacyRequestView>(items.Count);
        foreach (var r in items)
        {
            var subject = await SubjectAsync(r, cancellationToken).ConfigureAwait(false);
            var officer = r.AssignedOfficerId is { } a ? officers.GetValueOrDefault(a) : null;
            views.Add(new PrivacyRequestView(r, reminder, officer, now, CodeOf(codes, r), subject));
        }

        return views;
    }

    private async Task<PrivacySubject?> SubjectAsync(DataSubjectRequest request, CancellationToken cancellationToken)
    {
        if (request.CitizenId is { } citizenId)
        {
            return await store.FindCitizenAsync(citizenId, cancellationToken).ConfigureAwait(false) is { } c
                ? new PrivacySubject(c.FullName, Blank(c.NationalIdMasked))
                : null;
        }

        if (request.OrganizationId is { } organizationId)
        {
            return await store.FindOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false) is { } o
                ? new PrivacySubject(o.Name, Blank(o.TaxCodeMasked))
                : null;
        }

        return null;
    }

    private async Task<Dictionary<Guid, string?>> CaseCodesAsync(IReadOnlyList<DataSubjectRequest> items, CancellationToken cancellationToken)
    {
        var codes = new Dictionary<Guid, string?>();
        foreach (var caseId in items.Select(i => i.RelatedCaseId).OfType<Guid>().Distinct())
        {
            try
            {
                codes[caseId] = (await cases.FindAsync(caseId, cancellationToken).ConfigureAwait(false))?.CaseCode;
            }
            catch (GdddException ex) when (ex.Code == ErrorCodes.IntegrationUnavailable)
            {
                // QT-PR14: không gọi được transaction-service thì related_case_code null, không làm hỏng lượt đọc;
                // các hồ sơ còn lại của lượt này cũng null, không chờ thêm từng lời gọi.
                break;
            }
        }

        return codes;
    }

    private static string? CodeOf(Dictionary<Guid, string?> codes, DataSubjectRequest request) =>
        request.RelatedCaseId is { } id ? codes.GetValueOrDefault(id) : null;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
