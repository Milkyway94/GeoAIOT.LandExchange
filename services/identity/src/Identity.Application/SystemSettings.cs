using System.Globalization;
using System.Text.Json;
using Gddd.Errors;
using Microsoft.Extensions.Logging;

namespace Identity.Application;

/// <summary>Khoá cấu hình hệ thống (transaction.system_setting) mà identity-service đọc.</summary>
public static class SettingKeys
{
    /// <summary>Kỳ rà soát quyền định kỳ theo tháng (AC-034, docs/03 bảng system_setting).</summary>
    public const string AccessReviewMonths = "access_review_months";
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

    /// <summary>
    /// Xử lý sự kiện setting.changed: giữ giá trị mới làm giá trị đệm gần nhất và đánh dấu phải hỏi lại nguồn ở lần đọc
    /// kế tiếp. Khoá không theo dõi thì bỏ qua.
    /// </summary>
    public void OnSettingChanged(string settingKey, string? newValueJson)
    {
        if (settingKey != SettingKeys.AccessReviewMonths)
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

    private sealed record Entry(string Json, int? Version, DateTimeOffset FreshUntil);
}
