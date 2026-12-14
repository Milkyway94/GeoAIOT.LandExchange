using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Kết quả một lần kiểm kèm dữ liệu nguồn đã đọc.</summary>
public sealed record Article55Run(Article55Outcome Outcome, IReadOnlyList<RestrictionInfo> Restrictions, ParcelInfo? Parcel, DateTimeOffset CheckedAt);

/// <summary>Bản hiện hành (superseded_at IS NULL) của hai bảng kiểm sau một lần ghi.</summary>
public sealed record CurrentChecks(IReadOnlyList<VerificationCheck> Conditions, IReadOnlyList<SupplementaryCheck> Supplementary);

/// <summary>Giao dịch tường minh cho lệnh ghi nhiều bước (BR-015 cần đặt superseded_* trước khi thêm bản mới).</summary>
public static class Tx
{
    /// <summary>Mở giao dịch nếu chưa có; đã có thì trả null (giao dịch ngoài tự chốt).</summary>
    public static async Task<IDbContextTransaction?> BeginAsync(ITransactionDb db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Context.Database.CurrentTransaction is null
            ? await db.Context.Database.BeginTransactionAsync(cancellationToken)
            : null;
    }

    /// <summary>Chốt giao dịch do <see cref="BeginAsync"/> mở.</summary>
    public static Task CommitAsync(IDbContextTransaction? transaction, CancellationToken cancellationToken) =>
        transaction?.CommitAsync(cancellationToken) ?? Task.CompletedTask;
}

/// <summary>
/// Chạy phép kiểm 4 điều kiện Điều 55 và kiểm bổ sung thứ năm, đọc trực tiếp land-parcel-service (VNPT iLIS qua
/// đồng bộ, văn bản ngăn chặn) tại thời điểm kiểm. Ghi kết quả theo BR-015 (V005): mỗi lần kiểm là bản ghi mới, bản cũ
/// giữ lại với superseded_at, superseded_by; không sửa kết quả tại chỗ.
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
    /// Ghi kết quả tự kiểm (is_preliminary = true) của 4 điều kiện và kiểm bổ sung thứ năm thành bản ghi mới (BR-015).
    /// Cần giao dịch tường minh (<see cref="Tx.BeginAsync"/>). Trả bản hiện hành sau khi ghi.
    /// </summary>
    public async Task<CurrentChecks> AppendPreliminaryAsync(TransactionCase c, Article55Run run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(run);
        var conditions = run.Outcome.Conditions.Select(o => new VerificationCheck
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            ConditionCode = o.Code,
            IsPreliminary = true,
            LegalClause = o.LegalClause,
            Result = o.Result,
            DataSource = o.DataSource,
            SourceReference = o.SourceReference,
            RelatedRestrictionId = o.RelatedRestrictionId,
            CheckedAt = run.CheckedAt,
        }).ToList();
        var supplementary = run.Outcome.Supplementary.Select(s => new SupplementaryCheck
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            CheckCode = SupplementaryCheckCode.NoRightRestriction,
            IsPreliminary = true,
            LegalClause = s.LegalClause,
            Result = s.Result,
            DataSource = s.DataSource,
            SourceReference = s.SourceReference,
            RelatedRestrictionId = s.RelatedRestrictionId,
            CheckedAt = run.CheckedAt,
        }).ToList();
        await AppendAsync(c.Id, conditions, supplementary, run.CheckedAt, cancellationToken);
        return await CurrentAsync(c.Id, cancellationToken);
    }

    /// <summary>
    /// Thêm bản ghi kiểm mới, đặt superseded_at, superseded_by cho bản hiện hành cùng (điều kiện, loại kiểm) rồi mới thêm
    /// (chỉ mục duy nhất một phần uq_*_current không trì hoãn được, khoá ngoại superseded_by thì trì hoãn). Bắt buộc chạy
    /// trong giao dịch tường minh để hai bước cùng chốt hoặc cùng huỷ.
    /// </summary>
    public async Task AppendAsync(Guid caseId, IReadOnlyList<VerificationCheck> conditions, IReadOnlyList<SupplementaryCheck> supplementary, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        ArgumentNullException.ThrowIfNull(supplementary);
        if (db.Context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Ghi bản kiểm mới (BR-015) phải chạy trong giao dịch tường minh.");
        }

        var oldConditions = conditions.Count == 0 ? [] : await db.Verifications.IgnoreQueryFilters()
            .Where(v => v.CaseId == caseId && v.SupersededAt == null).ToListAsync(cancellationToken);
        var oldSupplementary = supplementary.Count == 0 ? [] : await db.SupplementaryChecks.IgnoreQueryFilters()
            .Where(v => v.CaseId == caseId && v.SupersededAt == null).ToListAsync(cancellationToken);
        var superseded = false;
        foreach (var n in conditions)
        {
            if (oldConditions.FirstOrDefault(o => o.ConditionCode == n.ConditionCode && o.IsPreliminary == n.IsPreliminary) is { } old)
            {
                old.SupersededAt = now;
                old.SupersededBy = n.Id;
                old.Version++;
                superseded = true;
            }
        }

        foreach (var n in supplementary)
        {
            if (oldSupplementary.FirstOrDefault(o => o.CheckCode == n.CheckCode && o.IsPreliminary == n.IsPreliminary) is { } old)
            {
                old.SupersededAt = now;
                old.SupersededBy = n.Id;
                old.Version++;
                superseded = true;
            }
        }

        if (superseded)
        {
            await db.SaveAsync(cancellationToken);
        }

        db.Verifications.AddRange(conditions);
        db.SupplementaryChecks.AddRange(supplementary);
    }

    /// <summary>Bản hiện hành của hai bảng kiểm (đã kiểm quyền đọc hồ sơ cha), gồm cả bản mới thêm chưa lưu.</summary>
    public async Task<CurrentChecks> CurrentAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var conditions = await db.Verifications.IgnoreQueryFilters().Where(v => v.CaseId == caseId && v.SupersededAt == null).ToListAsync(cancellationToken);
        var supplementary = await db.SupplementaryChecks.IgnoreQueryFilters().Where(v => v.CaseId == caseId && v.SupersededAt == null).ToListAsync(cancellationToken);
        var addedConditions = db.Verifications.Local.Where(v => v.CaseId == caseId && v.SupersededAt == null && !conditions.Contains(v));
        var addedSupplementary = db.SupplementaryChecks.Local.Where(v => v.CaseId == caseId && v.SupersededAt == null && !supplementary.Contains(v));
        return new CurrentChecks([.. conditions, .. addedConditions], [.. supplementary, .. addedSupplementary]);
    }

    /// <summary>Dòng hiển thị cho mỗi điều kiện: ưu tiên kết luận chính thức của cán bộ, không có thì bản tự kiểm.</summary>
    public static IReadOnlyList<VerificationCheck> Effective(IEnumerable<VerificationCheck> rows)
    {
        var current = rows.Where(r => r.SupersededAt == null).ToList();
        return [.. Article55.Codes.Select(code => current.Where(r => r.ConditionCode == code).OrderBy(r => r.IsPreliminary).FirstOrDefault()
            ?? new VerificationCheck
            {
                ConditionCode = code,
                LegalClause = Article55.LegalClause(code),
                Result = VerificationResult.Pending,
                IsPreliminary = true,
                DataSource = Article55.DefaultSource(code),
            })];
    }

    /// <summary>Kiểm bổ sung hiển thị: kết luận chính thức nếu có, không thì bản tự kiểm hiện hành.</summary>
    public static IReadOnlyList<SupplementaryCheck> EffectiveSupplementary(IEnumerable<SupplementaryCheck> rows)
    {
        var current = rows.Where(r => r.SupersededAt == null).ToList();
        return [.. Enum.GetValues<SupplementaryCheckCode>()
            .Select(code => current.Where(r => r.CheckCode == code).OrderBy(r => r.IsPreliminary).FirstOrDefault())
            .OfType<SupplementaryCheck>()];
    }

    /// <summary>
    /// Khối supplementary_checks: bản đã lưu nếu có, không thì kết quả tính trực tiếp từ nguồn
    /// (<paramref name="computed"/>), như trước khi có bảng supplementary_check.
    /// </summary>
    public static JsonArray SupplementaryNodes(IReadOnlyList<SupplementaryCheck> stored, IReadOnlyList<SupplementaryOutcome> computed)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(computed);
        var effective = EffectiveSupplementary(stored);
        return effective.Count > 0
            ? new JsonArray([.. effective.Select(Views.Supplementary)])
            : new JsonArray([.. computed.Select(Views.Supplementary)]);
    }

    /// <summary>VerificationSummary (OpenAPI): đúng 4 điều kiện, total_count = 4, khối kiểm bổ sung tách riêng.</summary>
    public static JsonObject Summary(IReadOnlyList<VerificationCheck> conditions, JsonArray supplementary, DateTimeOffset checkedAt)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        ArgumentNullException.ThrowIfNull(supplementary);
        var effective = Effective(conditions);
        var hasManual = effective.Any(c => c.Result == VerificationResult.ManualCheck);
        return new JsonObject
        {
            ["passed_count"] = effective.Count(c => c.Result == VerificationResult.Pass),
            ["total_count"] = Article55Outcome.TotalCount,
            ["is_preliminary"] = effective.Any(c => c.IsPreliminary),
            ["checked_at"] = Json.Time(checkedAt),
            ["conditions"] = new JsonArray([.. effective.Select(Views.VerificationCheck)]),
            ["supplementary_checks"] = supplementary,
            ["notice"] = hasManual
                ? "Có điều kiện chưa xác định được từ nguồn dữ liệu; cán bộ sẽ xác thực lại chính thức ở bước 3."
                : "Kết quả tự kiểm; cán bộ xác thực lại chính thức ở bước 3. Kiểm bổ sung không thuộc Điều 55 và không tính vào số điều kiện đạt.",
        };
    }
}
