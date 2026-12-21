using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Pricing.Application;
using Gddd.Pricing.Domain;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Pricing.Infrastructure;

/// <summary>
/// Cập nhật một hệ số K trong một giao dịch: kiểm khoá lạc quan If-Match, ghi giá trị cũ/mới vào outbox
/// audit.entry_recorded, không có nhánh bỏ qua kiểm toán. Không tạo bản kỳ mới và không đổi loại đất/địa bàn.
/// </summary>
public sealed class KCoefficientWriter(PricingDbContext db, TimeProvider timeProvider) : IKCoefficientWriter
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string ActionCode = "land_price.k_coefficient_update";

    /// <summary>Nhãn hành động.</summary>
    public const string ActionLabel = "Cập nhật hệ số K";

    /// <summary>Tên service ghi vào audit.entry_recorded.</summary>
    public const string SourceService = "pricing-service";

    /// <inheritdoc />
    public async Task<KCoefficient> UpdateAsync(Guid id, int expectedVersion, KCoefficientUpdate update, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var current = await db.KCoefficients.SingleOrDefaultAsync(k => k.Id == id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        if (current.Version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        var validFrom = update.ValidFrom ?? current.ValidFrom;
        var validTo = update.ValidToSpecified ? update.ValidTo : current.ValidTo;
        if (validTo is { } end && end <= validFrom)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("valid_to", "invalid_validity")]);
        }

        var before = Snapshot(current);
        try
        {
            current.Update(update.Coefficient, validFrom, validTo, update.LegalBasisSpecified ? update.LegalBasis : current.LegalBasis);
        }
        catch (PricingRuleException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("coefficient", ex.Issue)]);
        }

        var entry = new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = ActionCode,
            ActionLabel = ActionLabel,
            ActorRoleCode = actor.RoleCode,
            TargetType = "k_coefficient",
            TargetId = current.Id,
            TargetLabel = current.LandTypeCode + "/" + (current.AdminUnitCode ?? "all"),
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = SourceService,
            Details = new JsonObject
            {
                ["id"] = current.Id.ToString("D"),
                ["land_type_code"] = current.LandTypeCode,
                ["admin_unit_code"] = current.AdminUnitCode,
                ["old_value"] = before,
                ["new_value"] = Snapshot(current),
            },
        };
        AuditRecorder.Record(
            db,
            entry,
            EventActor.Officer(actor.OfficerId, ActorLabels.Officer(actor.FullName, actor.RoleCode)),
            actor.RequestId,
            timeProvider.GetUtcNow());

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return current;
    }

    private static JsonObject Snapshot(KCoefficient k) => new()
    {
        ["coefficient"] = ReferencePriceResult.FormatCoefficient(k.Coefficient),
        ["valid_from"] = k.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["valid_to"] = k.ValidTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["legal_basis"] = k.LegalBasis,
        ["version"] = k.Version,
    };
}
