using System.Globalization;
using System.Text.Json;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.Extensions.Logging;

namespace Identity.Application;

/// <summary>Khoá cấu hình hệ thống (transaction.system_setting) mà identity-service đọc.</summary>
public static class SettingKeys
{
    /// <summary>Kỳ rà soát quyền định kỳ theo tháng (AC-034, docs/03 bảng system_setting).</summary>
    public const string AccessReviewMonths = "access_review_months";

    /// <summary>
    /// Mốc nhắc trước hạn trả lời yêu cầu của chủ thể dữ liệu, theo giờ (db/transaction V001, khoảng 1–48). Tham số DUY
    /// NHẤT của nhóm thời hạn 72 giờ (QT-PR5); không có khoá nào đặt được chính thời hạn 72 giờ.
    /// </summary>
    public const string PrivacyRequestReminderHours = "privacy_request_reminder_hours";

    /// <summary>
    /// Loại bản ghi ghi mốc ngay ngoài tập bắt buộc của Gddd.Outbox (db/transaction V004, V010; docs/04 QT-PR12). Chỉ
    /// thêm được loại vào lớp tức thời, không bật tắt được việc ghi mốc (ràng buộc 6).
    /// </summary>
    public const string AnchorImmediate = "anchor_immediate";

    /// <summary>Khoá được đệm và làm mới khi nhận setting.changed.</summary>
    public static IReadOnlySet<string> Tracked { get; } =
        new HashSet<string>(StringComparer.Ordinal) { AccessReviewMonths, PrivacyRequestReminderHours, AnchorImmediate };
}

/// <summary>Một dòng system_setting đọc được từ service sở hữu.</summary>
/// <param name="Key">system_setting.key.</param>
/// <param name="ValueJson">system_setting.value dạng JSON.</param>
/// <param name="Version">system_setting.version.</param>
public sealed record SettingValue(string Key, string ValueJson, int Version);

/// <summary>
/// Nguồn cấu hình hệ thống: RPC gddd.transaction.v1.SettingService.GetSettings của transaction-service (task T2.C5,
/// đề xuất). identity-service không đọc schema transaction (ADR-001 hệ quả 1). Khoá không có trong system_setting thì
/// vắng mặt trong kết quả. Không gọi được thì ném lỗi (bên gọi quyết định dùng giá trị đệm).
/// </summary>
public interface ISettingSource
{
    /// <summary>Giá trị hiện hành của các khoá.</summary>
    Task<IReadOnlyList<SettingValue>> GetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);
}

/// <summary>Cấu hình hệ thống mà nghiệp vụ của identity-service dùng.</summary>
public interface ISystemSettings
{
    /// <summary>
    /// access_review_months (số nguyên dương). Không đọc được và chưa có giá trị đệm thì ném
    /// <see cref="GdddException"/> INTERNAL_ERROR, không tự đặt số.
    /// </summary>
    Task<int> AccessReviewMonthsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// privacy_request_reminder_hours (1–48). Chưa đọc được hoặc giá trị ngoài khoảng thì dùng mặc định 12 giờ do
    /// docs/03 mục 10.11 và docs/04 QT-PR5 nêu; mốc nhắc không làm thay đổi due_at.
    /// </summary>
    Task<int> PrivacyRequestReminderHoursAsync(CancellationToken cancellationToken);

    /// <summary>
    /// anchor_immediate: loại ghi mốc ngay thêm vào tập bắt buộc của Gddd.Outbox. Không đọc được thì tập rỗng: bản ghi
    /// vẫn ghi mốc (theo lô), không có nhánh nào bỏ ghi mốc (ràng buộc 6).
    /// </summary>
    Task<IReadOnlySet<LedgerRecordType>> AnchorImmediateTypesAsync(CancellationToken cancellationToken);
}

/// <summary>Tuỳ chọn đệm cấu hình hệ thống (mục <c>Gddd:Settings</c>).</summary>
public sealed class SettingCacheOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Settings";

    /// <summary>
    /// Thời gian giữ đệm trước khi hỏi lại transaction-service. Proto SettingService để thời gian này là cấu hình của
    /// bên gọi; 10 phút là đề xuất của service, không phải số liệu nghiệp vụ. Sự kiện setting.changed làm mới ngay.
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Đệm cấu hình hệ thống, dùng chung cả tiến trình (singleton). Đọc qua <see cref="ISettingSource"/>; hết hạn đệm hoặc
/// nhận sự kiện setting.changed thì hỏi lại. Không gọi được nguồn thì dùng giá trị đệm gần nhất (kể cả giá trị mới nhận
/// từ sự kiện); chưa từng có giá trị thì báo lỗi rõ, không bịa số.
/// </summary>
public sealed partial class CachedSystemSettings(
    ISettingSource source,
    SettingCacheOptions options,
    TimeProvider time,
    ILogger<CachedSystemSettings> logger) : ISystemSettings
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<int> AccessReviewMonthsAsync(CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(SettingKeys.AccessReviewMonths, cancellationToken).ConfigureAwait(false);
        if (TryParsePositiveInt(json, out var months))
        {
            return months;
        }

        throw Missing(SettingKeys.AccessReviewMonths, "giá trị không phải số nguyên dương");
    }

    /// <inheritdoc />
    public async Task<int> PrivacyRequestReminderHoursAsync(CancellationToken cancellationToken)
    {
        try
        {
            var json = await GetJsonAsync(SettingKeys.PrivacyRequestReminderHours, cancellationToken).ConfigureAwait(false);
            if (TryParsePositiveInt(json, out var hours) && hours <= MaxReminderHours)
            {
                return hours;
            }
        }
        catch (GdddException ex)
        {
            LogReminderDefault(logger, ex, SettingKeys.PrivacyRequestReminderHours);
        }

        return Identity.Domain.PrivacyDeadline.DefaultReminderHours;
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<LedgerRecordType>> AnchorImmediateTypesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var json = await GetJsonAsync(SettingKeys.AnchorImmediate, cancellationToken).ConfigureAwait(false);
            return ParseLedgerTypes(json);
        }
        catch (GdddException ex)
        {
            LogAnchorImmediateUnavailable(logger, ex, SettingKeys.AnchorImmediate);
            return new HashSet<LedgerRecordType>();
        }
    }

    /// <summary>Mảng JSON tên ledger_record_type; tên lạ bỏ qua.</summary>
    internal static IReadOnlySet<LedgerRecordType> ParseLedgerTypes(string? json)
    {
        var result = new HashSet<LedgerRecordType>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var text = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                foreach (var type in Enum.GetValues<LedgerRecordType>())
                {
                    if (string.Equals(AuditRecorder.ToText(type), text, StringComparison.Ordinal))
                    {
                        result.Add(type);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Giá trị hỏng: chỉ còn tập bắt buộc, vẫn ghi mốc.
        }

        return result;
    }

    /// <summary>Cận trên của privacy_request_reminder_hours (system_setting.max_value ở db/transaction V001).</summary>
    internal const int MaxReminderHours = 48;

    /// <summary>
    /// Xử lý sự kiện setting.changed: giữ giá trị mới làm giá trị đệm gần nhất và đánh dấu phải hỏi lại nguồn ở lần đọc
    /// kế tiếp. Khoá không theo dõi thì bỏ qua.
    /// </summary>
    public void OnSettingChanged(string settingKey, string? newValueJson)
    {
        if (!SettingKeys.Tracked.Contains(settingKey))
        {
            return;
        }

        lock (_gate)
        {
            var previous = _entries.GetValueOrDefault(settingKey);
            var json = string.IsNullOrWhiteSpace(newValueJson) ? previous?.Json : newValueJson;
            if (json is null)
            {
                _entries.Remove(settingKey);
                return;
            }

            _entries[settingKey] = new Entry(json, previous?.Version, DateTimeOffset.MinValue);
        }
    }

    /// <summary>Số nguyên dương từ JSON (<c>6</c> hoặc <c>"6"</c>).</summary>
    internal static bool TryParsePositiveInt(string? json, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var ok = root.ValueKind switch
            {
                JsonValueKind.Number => root.TryGetInt32(out value),
                JsonValueKind.String => int.TryParse(root.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value),
                _ => false,
            };
            return ok && value > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<string> GetJsonAsync(string key, CancellationToken cancellationToken)
    {
        Entry? cached;
        var now = time.GetUtcNow();
        lock (_gate)
        {
            cached = _entries.GetValueOrDefault(key);
        }

        if (cached is not null && now < cached.FreshUntil)
        {
            return cached.Json;
        }

        try
        {
            var values = await source.GetAsync([key], cancellationToken).ConfigureAwait(false);
            var found = values.FirstOrDefault(v => v.Key == key);
            if (found is null)
            {
                // Khoá chưa có trong system_setting: xử lý như chưa cấu hình (proto SettingService).
                LogKeyAbsent(logger, key);
                return cached?.Json ?? throw Missing(key, "khoá chưa có trong system_setting");
            }

            var entry = new Entry(found.ValueJson, found.Version, now + options.CacheDuration);
            lock (_gate)
            {
                _entries[key] = entry;
            }

            return entry.Json;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not GdddException)
        {
            if (cached is not null)
            {
                LogUsingStale(logger, ex, key);
                return cached.Json;
            }

            throw Missing(key, "không gọi được SettingService của transaction-service", ex);
        }
    }

    private static GdddException Missing(string key, string why, Exception? inner = null) =>
        new(ErrorCodes.InternalError, innerException: new InvalidOperationException(
            $"Chưa có giá trị cấu hình {key}: {why}, và chưa có giá trị đệm. Không dùng số tự đặt.", inner));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không đọc được cấu hình {Key} từ transaction-service; dùng giá trị đệm gần nhất")]
    private static partial void LogUsingStale(ILogger logger, Exception exception, string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Khoá cấu hình {Key} không có trong system_setting")]
    private static partial void LogKeyAbsent(ILogger logger, string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chưa đọc được {Key}; dùng mốc nhắc mặc định 12 giờ theo docs/03 mục 10.11")]
    private static partial void LogReminderDefault(ILogger logger, Exception exception, string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chưa đọc được {Key}; chỉ tập ghi mốc ngay bắt buộc, loại khác ghi mốc theo lô")]
    private static partial void LogAnchorImmediateUnavailable(ILogger logger, Exception exception, string key);

    private sealed record Entry(string Json, int? Version, DateTimeOffset FreshUntil);
}
