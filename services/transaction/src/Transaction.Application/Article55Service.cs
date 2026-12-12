using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Kết quả một lần kiểm kèm dữ liệu nguồn đã đọc.</summary>
public sealed record Article55Run(Article55Outcome Outcome, IReadOnlyList<RestrictionInfo> Restrictions, ParcelInfo? Parcel, DateTimeOffset CheckedAt);

/// <summary>
/// Chạy phép kiểm 4 điều kiện Điều 55 và kiểm bổ sung thứ năm, đọc trực tiếp land-parcel-service (VNPT iLIS qua
/// đồng bộ, văn bản ngăn chặn) tại thời điểm kiểm.
/// </summary>
public sealed class Article55Service(ITransactionDb db, IParcelDirectory parcels, IOptions<CaseOptions> options, CaseWorkflow workflow)
{
    /// <summary>Đọc nguồn và kiểm. Nguồn không phản hồi thì mọi điều kiện cần nguồn là manual_check (không bao giờ pass).</summary>
    public async Task<Article55Run> RunAsync(TransactionCase c, CaseSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(settings);
        ParcelInfo? parcel = null;
        IReadOnlyList<RestrictionInfo> restrictions = [];
        var available = true;
        try
        {
            parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken);
            restrictions = await parcels.ListActiveRestrictionsAsync(c.ParcelId, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.IntegrationUnavailable)
        {
            available = false;
        }

        var now = workflow.Now();
        var facts = new ParcelFacts(
            available && parcel is not null,
            parcel?.IsDigitized ?? false,
            parcel?.Certificates.FirstOrDefault(x => x.Status == "issued")?.CertificateNo,
            parcel?.TermType,
            parcel?.TermEndDate,
            [.. restrictions.Select(r => r.ToFact())]);
        var today = DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(now).DateTime);
        var outcome = Article55.Evaluate(facts, today, settings.EnabledConditions, options.Value.CourtConnected);
        return new Article55Run(outcome, restrictions, parcel, now);
    }

    /// <summary>
    /// Ghi kết quả tự kiểm (is_preliminary = true). Lược đồ có UNIQUE (case_id, condition_code, is_preliminary) nên
    /// cập nhật dòng cũ thay vì sinh dòng mới như BR-015 (ghi ở "Cần sửa hợp đồng" của báo cáo T2.6).
    /// </summary>
    public async Task<IReadOnlyList<VerificationCheck>> SavePreliminaryAsync(TransactionCase c, Article55Run run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(run);
        var existing = await db.Verifications.IgnoreQueryFilters()
            .Where(v => v.CaseId == c.Id && v.IsPreliminary)
            .ToListAsync(cancellationToken);
        var result = new List<VerificationCheck>();
        foreach (var o in run.Outcome.Conditions)
        {
            var row = existing.FirstOrDefault(v => v.ConditionCode == o.Code);
            if (row is null)
            {
                row = new VerificationCheck { Id = Guid.CreateVersion7(), CaseId = c.Id, ConditionCode = o.Code, IsPreliminary = true };
                db.Verifications.Add(row);
            }
            else
            {
                row.Version++;
            }

            row.LegalClause = o.LegalClause;
            row.Result = o.Result;
            row.DataSource = o.DataSource;
            row.SourceReference = o.SourceReference;
            row.RelatedRestrictionId = o.RelatedRestrictionId;
            row.CheckedBy = null;
            row.CheckedAt = run.CheckedAt;
            result.Add(row);
        }

        return result;
    }

    /// <summary>Dòng hiển thị cho mỗi điều kiện: ưu tiên kết luận chính thức của cán bộ, không có thì bản tự kiểm.</summary>
    public static IReadOnlyList<VerificationCheck> Effective(IEnumerable<VerificationCheck> rows) =>
        [.. Article55.Codes.Select(code => rows.Where(r => r.ConditionCode == code).OrderBy(r => r.IsPreliminary).FirstOrDefault()
            ?? new VerificationCheck
            {
                ConditionCode = code,
                LegalClause = Article55.LegalClause(code),
                Result = VerificationResult.Pending,
                IsPreliminary = true,
                DataSource = Article55.DefaultSource(code),
            })];

    /// <summary>VerificationSummary (OpenAPI): đúng 4 điều kiện, total_count = 4, khối kiểm bổ sung tách riêng.</summary>
    public static JsonObject Summary(IReadOnlyList<VerificationCheck> conditions, IReadOnlyList<SupplementaryOutcome> supplementary, DateTimeOffset checkedAt)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        ArgumentNullException.ThrowIfNull(supplementary);
        var hasManual = conditions.Any(c => c.Result == VerificationResult.ManualCheck);
        return new JsonObject
        {
            ["passed_count"] = conditions.Count(c => c.Result == VerificationResult.Pass),
            ["total_count"] = Article55Outcome.TotalCount,
            ["is_preliminary"] = conditions.Any(c => c.IsPreliminary),
            ["checked_at"] = Json.Time(checkedAt),
            ["conditions"] = new JsonArray([.. conditions.Select(Views.VerificationCheck)]),
            ["supplementary_checks"] = new JsonArray([.. supplementary.Select(Views.Supplementary)]),
            ["notice"] = hasManual
                ? "Có điều kiện chưa xác định được từ nguồn dữ liệu; cán bộ sẽ xác thực lại chính thức ở bước 3."
                : "Kết quả tự kiểm; cán bộ xác thực lại chính thức ở bước 3. Kiểm bổ sung không thuộc Điều 55 và không tính vào số điều kiện đạt.",
        };
    }
}
