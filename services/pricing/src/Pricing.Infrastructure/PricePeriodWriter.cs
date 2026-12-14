using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Outbox;
using Gddd.Pricing.Application;
using Gddd.Pricing.Domain;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Pricing.Infrastructure;

/// <summary>
/// Ghi kỳ bảng giá mới trong một giao dịch: khoá tư vấn theo bảng (hai lần ban hành không chạy chồng
/// nhau), đóng hiệu lực kỳ đang áp dụng và hệ số K bị thay, thêm vùng, dòng giá, hệ số K, và ghi sự kiện
/// audit.entry_recorded vào outbox (Gddd.Outbox.AuditRecorder). Không có cờ hay nhánh nào bỏ qua ghi
/// kiểm toán.
/// </summary>
public sealed class PricePeriodWriter(PricingDbContext db, TimeProvider timeProvider) : IPricePeriodWriter
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string ActionCode = "land_price.period_issue";

    /// <summary>Nhãn hành động.</summary>
    public const string ActionLabel = "Ban hành bảng giá đất kỳ mới";

    /// <summary>Tên service ghi vào audit.entry_recorded (source_service, EventCatalog.Services).</summary>
    public const string SourceService = "pricing-service";

    private const string LockKey = "pricing.land_price_period";

    /// <inheritdoc />
    public async Task<(IssueWriteOutcome Outcome, int ClosedRows)> IssueAsync(PricePeriodContent content, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(actor);
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({LockKey}))", cancellationToken).ConfigureAwait(false);
            if (await db.Zones.AnyAsync(z => z.PricePeriodId == content.PeriodId, cancellationToken).ConfigureAwait(false))
            {
                return (IssueWriteOutcome.AlreadyExists, 0);
            }

            var closedRows = await CloseOpenPriceRowsAsync(content.ValidFrom, cancellationToken).ConfigureAwait(false);
            var closedK = await CloseReplacedCoefficientsAsync(content, cancellationToken).ConfigureAwait(false);
            var added = AddContent(content);
            RecordAudit(content, actor, closedRows, closedK, added);

            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                return (IssueWriteOutcome.AlreadyExists, 0);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (IssueWriteOutcome.Created, closedRows.Count);
        }
    }

    private async Task<List<LandPriceTableRow>> CloseOpenPriceRowsAsync(DateOnly validFrom, CancellationToken cancellationToken)
    {
        var open = await db.PriceRows.Where(r => r.ValidTo == null).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var row in open)
        {
            row.CloseValidity(validFrom); // ném overlaps_existing_period khi kỳ đang áp dụng bắt đầu từ ngày đó trở đi
        }

        return open;
    }

    private async Task<List<KCoefficient>> CloseReplacedCoefficientsAsync(PricePeriodContent content, CancellationToken cancellationToken)
    {
        var closed = new List<KCoefficient>();
        if (content.KCoefficients.Count == 0)
        {
            return closed;
        }

        var landTypes = content.KCoefficients.Select(k => k.LandTypeCode).Distinct().ToList();
        var open = await db.KCoefficients.Where(k => k.ValidTo == null && landTypes.Contains(k.LandTypeCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var replacement in content.KCoefficients)
        {
            foreach (var current in open.Where(k => k.LandTypeCode == replacement.LandTypeCode && k.AdminUnitCode == replacement.AdminUnitCode))
            {
                current.CloseValidity(content.ValidFrom);
                closed.Add(current);
            }
        }

        return closed;
    }

    private (List<LandPriceZone> Zones, List<LandPriceTableRow> Rows, List<KCoefficient> Ks) AddContent(PricePeriodContent content)
    {
        var zones = content.Zones
            .Select(z => LandPriceZone.Create(content.PeriodId, z.ZoneCode, z.Name, z.AdminUnitCode, z.StreetName, z.SegmentDesc))
            .ToList();
        var zoneIds = zones.ToDictionary(z => z.ZoneCode, z => z.Id, StringComparer.Ordinal);
        var rows = content.Prices
            .Select(p => LandPriceTableRow.Create(
                content.PeriodId, content.PeriodName, zoneIds[p.ZoneCode], p.LandTypeCode, p.Position, p.PositionDesc,
                MoneyVnd.FromDong(p.PricePerM2), content.ValidFrom, content.LegalBasis))
            .ToList();
        var ks = content.KCoefficients
            .Select(k => KCoefficient.Create(k.LandTypeCode, k.AdminUnitCode, k.Coefficient, content.ValidFrom, k.LegalBasis))
            .ToList();
        db.Zones.AddRange(zones);
        db.PriceRows.AddRange(rows);
        db.KCoefficients.AddRange(ks);
        return (zones, rows, ks);
    }

    private void RecordAudit(
        PricePeriodContent content,
        ActorContext actor,
        List<LandPriceTableRow> closedRows,
        List<KCoefficient> closedK,
        (List<LandPriceZone> Zones, List<LandPriceTableRow> Rows, List<KCoefficient> Ks) added)
    {
        // BR-023: ghi người thực hiện, giá trị cũ và giá trị mới. Giá trị cũ của kỳ trước chỉ là valid_to
        // (trống → ngày bắt đầu kỳ mới); giá của kỳ trước không đổi.
        var closedPeriods = new JsonArray();
        foreach (var group in closedRows.GroupBy(r => r.PeriodId))
        {
            closedPeriods.Add((JsonNode)new JsonObject
            {
                ["period_id"] = group.Key.ToString("D"),
                ["period_name"] = group.First().PeriodName,
                ["row_count"] = group.Count(),
                ["valid_to_old"] = null,
                ["valid_to_new"] = Date(content.ValidFrom),
            });
        }

        var closedCoefficients = new JsonArray();
        foreach (var k in closedK)
        {
            closedCoefficients.Add((JsonNode)new JsonObject
            {
                ["id"] = k.Id.ToString("D"),
                ["land_type_code"] = k.LandTypeCode,
                ["admin_unit_code"] = k.AdminUnitCode,
                ["coefficient"] = ReferencePriceResult.FormatCoefficient(k.Coefficient),
                ["valid_to_old"] = null,
                ["valid_to_new"] = Date(content.ValidFrom),
            });
        }

        var newCoefficients = new JsonArray();
        foreach (var k in added.Ks)
        {
            newCoefficients.Add((JsonNode)new JsonObject
            {
                ["id"] = k.Id.ToString("D"),
                ["land_type_code"] = k.LandTypeCode,
                ["admin_unit_code"] = k.AdminUnitCode,
                ["coefficient"] = ReferencePriceResult.FormatCoefficient(k.Coefficient),
                ["valid_from"] = Date(k.ValidFrom),
            });
        }

        var entry = new AuditEntry
        {
            // Đề xuất của service: ban hành bảng giá là thay đổi cấu hình (docs/09 mục 9.5 nhóm "Cấu hình"),
            // không mang ledger_record — enum ledger_record_type không có loại cho bảng giá
            // (ghi ở "CẦN CHỐT gặp phải" của báo cáo T1.8).
            Category = AuditCategory.ConfigChange,
            ActionCode = ActionCode,
            ActionLabel = ActionLabel,
            ActorRoleCode = actor.RoleCode,
            TargetType = "land_price_table",
            TargetId = content.PeriodId,
            TargetLabel = content.PeriodName,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = SourceService,
            Details = new JsonObject
            {
                ["period_id"] = content.PeriodId.ToString("D"),
                ["valid_from"] = Date(content.ValidFrom),
                ["legal_basis"] = content.LegalBasis,
                ["zone_count"] = added.Zones.Count,
                ["price_row_count"] = added.Rows.Count,
                ["content_sha256"] = content.Fingerprint(),
                ["closed_periods"] = closedPeriods,
                ["closed_k_coefficients"] = closedCoefficients,
                ["new_k_coefficients"] = newCoefficients,
            },
        };
        AuditRecorder.Record(
            db,
            entry,
            // QT-AA1: nhãn hiển thị "<họ tên> (<tên vai trò>)", thiếu họ tên thì tên vai trò.
            EventActor.Officer(actor.OfficerId, ActorLabels.Officer(actor.FullName, actor.RoleCode)),
            actor.RequestId,
            timeProvider.GetUtcNow());
    }

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
