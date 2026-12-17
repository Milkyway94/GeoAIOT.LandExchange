using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Đánh giá cờ rủi ro của hồ sơ (BR-060..BR-063). Chạy dưới tài khoản dịch vụ vì chính sách hàng
/// p_case_risk_flag_officer chỉ cho người đọc nội dung hồ sơ ghi bảng này. Mỗi mã cờ một dòng (uq_risk_flag); cờ đã
/// mở thì cập nhật giá trị phát hiện, không mở lại cờ đã được rà soát.
/// </summary>
public sealed class RiskFlagEvaluator(ITransactionDb db, CaseWorkflow workflow, IReferencePriceSource prices)
{
    /// <summary>Đánh giá, lưu và phát case.risk_flagged cho cờ mới. Trả mọi cờ của hồ sơ.</summary>
    public async Task<IReadOnlyList<CaseRiskFlag>> EvaluateAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var c = await db.Cases.FirstOrDefaultAsync(x => x.Id == caseId, cancellationToken) ?? throw Errors.NotFound();
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var existing = await db.RiskFlags.Where(f => f.CaseId == caseId).ToListAsync(cancellationToken);
        var now = workflow.Now();

        if (c.PriceDeviationPct is { } deviation && deviation < -settings.PriceUnderreportPct)
        {
            Raise(c, existing, RiskFlagCode.LowPrice, "warning",
                $"Giá khai thấp hơn giá tham chiếu {Percent(deviation)}%, vượt ngưỡng {Percent(settings.PriceUnderreportPct)}%.",
                new JsonObject { ["price_deviation_pct"] = deviation, ["declared_price_vnd"] = Json.Money(c.DeclaredPriceVnd), ["reference_price_vnd"] = Json.Money(c.ReferencePriceVnd) },
                new JsonObject { ["price_underreport_pct"] = settings.PriceUnderreportPct },
                now);
        }

        // QT-AC14 (T3.C3, đề xuất; CẦN CHỐT: CC-208): cờ high_value dùng đúng giá trị và căn cứ của duyệt hai cấp, không riêng
        // giá khai; căn cứ none thì không bật cờ. Ngưỡng chưa cấu hình (NB-04) thì không đánh giá cờ này; duyệt hồ sơ trả 503.
        var value = await OfficerCaseCommands.TransactionValueAsync(db, prices, c, now, cancellationToken);
        if (settings.TwoLevelApprovalVnd is { } twoLevelThreshold && value.Basis != TransactionValueBasis.None && value.Exceeds(twoLevelThreshold))
        {
            Raise(c, existing, RiskFlagCode.HighValue, "info",
                "Giá trị giao dịch vượt ngưỡng duyệt hai cấp.",
                new JsonObject { ["transaction_value_vnd"] = value.AmountVnd, ["transaction_value_basis"] = EnumText.Of(value.Basis) },
                new JsonObject { ["two_level_approval_vnd"] = twoLevelThreshold },
                now);
        }

        var since = now.AddMonths(-settings.QuickResaleMonths);
        var previous = await db.Cases
            .Where(x => x.ParcelId == c.ParcelId && x.Id != c.Id && x.State == CaseState.Completed && x.CompletedAt >= since)
            .OrderByDescending(x => x.CompletedAt)
            .Select(x => new { x.CaseCode, x.CompletedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is not null)
        {
            Raise(c, existing, RiskFlagCode.QuickResale, "warning",
                $"Thửa đất vừa hoàn tất giao dịch {previous.CaseCode} chưa đủ {settings.QuickResaleMonths} tháng.",
                new JsonObject { ["previous_case_code"] = previous.CaseCode, ["previous_completed_at"] = Json.Time(previous.CompletedAt) },
                new JsonObject { ["quick_resale_months"] = settings.QuickResaleMonths },
                now);
        }

        await AccumulationAsync(c, existing, settings, now, cancellationToken);
        await db.SaveAsync(cancellationToken);
        return existing;
    }

    private async Task AccumulationAsync(TransactionCase c, List<CaseRiskFlag> existing, CaseSettings settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (c.CaseType != CaseType.Transfer)
        {
            return;
        }

        var receiverHashes = await db.Parties
            .Where(p => p.CaseId == c.Id && p.Role == CasePartyRole.Transferee && p.NationalIdHash != null)
            .Select(p => p.NationalIdHash!)
            .ToListAsync(cancellationToken);
        var yearAgo = now.AddMonths(-12);
        foreach (var hash in receiverHashes)
        {
            var parcels = await db.Parties
                .Where(p => p.Role == CasePartyRole.Transferee && p.NationalIdHash == hash && p.CaseId != c.Id)
                .Join(db.Cases, p => p.CaseId, x => x.Id, (p, x) => x)
                .Where(x => x.State != CaseState.Draft && x.State != CaseState.Rejected && x.State != CaseState.Returned
                    && x.State != CaseState.Cancelled && x.SubmittedAt >= yearAgo)
                .Select(x => x.ParcelId)
                .Distinct()
                .CountAsync(cancellationToken);
            if (parcels + 1 > settings.LandAccumulationParcels)
            {
                Raise(c, existing, RiskFlagCode.LandAccumulation, "warning",
                    $"Bên nhận chuyển nhượng đã nhận {parcels + 1} thửa trong 12 tháng, vượt ngưỡng {settings.LandAccumulationParcels}.",
                    new JsonObject { ["parcel_count_12m"] = parcels + 1 },
                    new JsonObject { ["land_accumulation_parcels_12m"] = settings.LandAccumulationParcels },
                    now);
                return;
            }
        }
    }

    private void Raise(TransactionCase c, List<CaseRiskFlag> existing, RiskFlagCode code, string severity, string message, JsonObject detected, JsonObject threshold, DateTimeOffset now)
    {
        var flag = existing.FirstOrDefault(f => f.FlagCode == code);
        if (flag is not null)
        {
            if (flag.Status == RiskFlagStatus.Open)
            {
                flag.Message = message;
                flag.DetectedValue = detected.ToJsonString();
                flag.ThresholdValue = threshold.ToJsonString();
                flag.Version++;
            }

            return;
        }

        flag = new CaseRiskFlag
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            FlagCode = code,
            Severity = severity,
            DetectedValue = detected.ToJsonString(),
            ThresholdValue = threshold.ToJsonString(),
            Message = message,
            Status = RiskFlagStatus.Open,
            DetectedAt = now,
        };
        db.RiskFlags.Add(flag);
        existing.Add(flag);
        workflow.Enqueue("case.risk_flagged", c.Id, now, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["flag_code"] = EnumText.Of(code),
            ["severity"] = severity,
            ["detected_value"] = detected.DeepClone(),
            ["threshold_value"] = threshold.DeepClone(),
        });
    }

    /// <summary>Định dạng phần trăm lệch giá kiểu Việt Nam (13,87).</summary>
    public static string Percent(decimal value) => Math.Abs(value).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Ngày hiển thị.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(VietnamTime.ToDisplay(now).DateTime);
}
