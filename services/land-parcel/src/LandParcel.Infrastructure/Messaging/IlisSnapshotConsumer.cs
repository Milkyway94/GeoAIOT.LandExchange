using System.Globalization;
using System.Text.Json;
using Gddd.Time;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Messaging;

/// <summary>
/// Tiêu thụ gddd.domain.ilis: ilis.parcel_snapshot_synced của integration-gateway (contracts/events/catalog.yaml).
/// Thông điệp sai lược đồ thì ghi nhật ký rồi bỏ qua; lỗi xử lý thì bộ tiêu thụ chung thử lại.
/// </summary>
public sealed partial class IlisSnapshotConsumer(
    IServiceScopeFactory scopeFactory,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<IlisSnapshotConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "ilis-snapshot-consumer";

    /// <summary>Tên sự kiện.</summary>
    public const string EventName = "ilis.parcel_snapshot_synced";

    /// <inheritdoc />
    protected override string Topic => "gddd.domain.ilis";

    /// <inheritdoc />
    protected override string GroupSuffix => "ilis-snapshot";

    /// <inheritdoc />
    protected override async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        if (received.EventName != EventName || received.EventVersion != 1)
        {
            return;
        }

        var evt = Parse(received);
        if (evt is null)
        {
            LogMalformedPayload(logger, received.EventId);
            return;
        }

        await using var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId);
        await scope.ServiceProvider.GetRequiredService<IlisSnapshotCommands>().HandleAsync(evt, cancellationToken);
    }

    /// <summary>Đọc payload ilis.parcel_snapshot_synced v1; null khi thiếu trường bắt buộc hoặc sai kiểu.</summary>
    public static IlisParcelSnapshotEvent? Parse(ReceivedEvent received)
    {
        ArgumentNullException.ThrowIfNull(received);
        try
        {
            var p = received.Payload;
            var parcel = p.GetProperty("parcel");
            var snapshotParcel = new IlisSnapshotParcel(
                RequiredString(parcel, "map_sheet_no"),
                RequiredString(parcel, "parcel_no"),
                OptionalString(parcel, "admin_unit_code"),
                OptionalString(parcel, "address_text"),
                Decimal(parcel.GetProperty("area_m2")),
                RequiredString(parcel, "land_type_code"),
                Enum<LandUseTermType>(parcel, "term_type"),
                OptionalDate(parcel, "term_end_date"));
            return new IlisParcelSnapshotEvent(
                received.EventId,
                received.RequestId,
                RequiredString(p, "ilis_parcel_id"),
                OptionalGuid(p, "parcel_id"),
                OptionalGuid(p, "sync_job_id"),
                OptionalTimestamp(p, "source_updated_at"),
                OptionalTimestamp(p, "fetched_at") ?? throw new FormatException("fetched_at"),
                snapshotParcel,
                [.. p.GetProperty("certificates").EnumerateArray().Select(c => new IlisSnapshotCertificate(
                    OptionalString(c, "ilis_certificate_id"), RequiredString(c, "certificate_no"), OptionalDate(c, "issued_date"),
                    Enum<CertificateStatus>(c, "status"), OptionalString(c, "replaced_by_certificate_no")))],
                [.. p.GetProperty("land_users").EnumerateArray().Select(u => new IlisSnapshotLandUser(
                    Enum<PartyKind>(u, "owner_kind"), OptionalString(u, "owner_ref_hash")?.ToLowerInvariant(), OptionalString(u, "owner_ref_masked"),
                    RequiredString(u, "owner_name_masked", allowEmpty: true), OptionalDecimal(u, "share_ratio")))],
                [.. p.GetProperty("restrictions").EnumerateArray().Select(r => new IlisSnapshotRestriction(
                    RequiredString(r, "document_no"), Enum<RestrictionType>(r, "restriction_type"), RequiredString(r, "issuing_authority"),
                    OptionalDate(r, "effective_from") ?? throw new FormatException("effective_from"), OptionalDate(r, "effective_to")))]);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static string RequiredString(JsonElement e, string name, bool allowEmpty = false)
    {
        var value = e.GetProperty(name).GetString() ?? throw new FormatException(name);
        return allowEmpty || value.Length > 0 ? value : throw new FormatException(name);
    }

    private static string? OptionalString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Guid? OptionalGuid(JsonElement e, string name) =>
        OptionalString(e, name) is { } s ? Guid.Parse(s, CultureInfo.InvariantCulture) : null;

    private static DateOnly? OptionalDate(JsonElement e, string name) =>
        OptionalString(e, name) is { } s ? DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    // Mốc thời gian từ iLIS có thể mang độ lệch +07:00; Npgsql chỉ ghi timestamptz độ lệch 0 nên chuẩn hoá về UTC.
    private static DateTimeOffset? OptionalTimestamp(JsonElement e, string name) =>
        OptionalString(e, name) is { } s ? VietnamTime.ToStorage(DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.None)) : null;

    // types.v1 khai area_m2, share_ratio là chuỗi thập phân (không dùng số thực); số JSON cũng nhận.
    private static decimal Decimal(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.GetDecimal(),
        JsonValueKind.String => decimal.Parse(v.GetString()!, NumberStyles.Number, CultureInfo.InvariantCulture),
        _ => throw new FormatException("decimal"),
    };

    private static decimal? OptionalDecimal(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? Decimal(v) : null;

    private static TEnum Enum<TEnum>(JsonElement e, string name)
        where TEnum : struct, Enum =>
        EnumText.TryParse<TEnum>(OptionalString(e, name), out var value) ? value : throw new FormatException(name);

    [LoggerMessage(Level = LogLevel.Error, Message = "Bỏ qua ilis.parcel_snapshot_synced {EventId}: payload sai lược đồ")]
    private static partial void LogMalformedPayload(ILogger logger, Guid eventId);
}
