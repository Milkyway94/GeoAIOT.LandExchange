using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Gddd.Errors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Reporting.Infrastructure.ClickHouse;

/// <summary>Cấu hình kho báo cáo ClickHouse (mục <c>ClickHouse</c>). Mật khẩu lấy từ kho bí mật, không ghi trong tệp cấu hình.</summary>
public sealed class ClickHouseOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "ClickHouse";

    /// <summary>Địa chỉ giao diện HTTP, ví dụ http://clickhouse:8123.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>CSDL chứa bảng fact_*, dim_* do dbt dựng (infra/etl/dbt).</summary>
    public string Database { get; set; } = "reporting";

    /// <summary>Tài khoản chỉ đọc của reporting-service.</summary>
    public string User { get; set; } = "default";

    /// <summary>Mật khẩu.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Thời gian chờ tối đa một truy vấn.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Một tham số truy vấn có kiểu (cú pháp <c>{name:Type}</c> của ClickHouse).</summary>
/// <param name="Name">Tên.</param>
/// <param name="Value">Giá trị đã định dạng theo kiểu (chuỗi thô, không trích dẫn).</param>
internal sealed record ClickHouseParameter(string Name, string Value)
{
    /// <summary>Giá trị NULL trong định dạng TSV của tham số.</summary>
    public const string Null = "\\N";

    public static ClickHouseParameter Text(string name, string? value) => new(name, value is null ? Null : Escape(value));

    public static ClickHouseParameter Uuid(string name, Guid? value) => new(name, value?.ToString("D") ?? Null);

    public static ClickHouseParameter Time(string name, DateTimeOffset value) =>
        new(name, value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture));

    public static ClickHouseParameter Int(string name, long value) => new(name, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Mảng chuỗi dạng <c>['a','b']</c>, mỗi phần tử đã thoát ký tự.</summary>
    public static ClickHouseParameter Strings(string name, IEnumerable<string> values) =>
        new(name, "[" + string.Join(',', values.Select(v => "'" + v.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "'")) + "]");

    // Giá trị tham số truyền theo định dạng TSV: thoát dấu gạch ngược, tab, xuống dòng.
    private static string Escape(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal);
}

/// <summary>
/// Client HTTP của ClickHouse: mọi giá trị đi qua tham số có kiểu (<c>param_*</c>), không ghép chuỗi người dùng vào câu
/// truy vấn. Kết quả dạng JSONEachRow. Lỗi kết nối, lỗi máy chủ thành 503 INTEGRATION_UNAVAILABLE.
/// </summary>
public sealed partial class ClickHouseClient(HttpClient http, IOptions<ClickHouseOptions> options, ILogger<ClickHouseClient> logger)
{
    private ClickHouseOptions Options => options.Value;

    /// <summary>Chạy câu truy vấn đọc, trả các dòng JSON.</summary>
    internal async Task<IReadOnlyList<JsonElement>> QueryAsync(string sql, IReadOnlyList<ClickHouseParameter> parameters, CancellationToken cancellationToken)
    {
        var endpoint = Options.Endpoint ?? throw new InvalidOperationException("Thiếu ClickHouse:Endpoint.");
        var query = new StringBuilder("?database=").Append(Uri.EscapeDataString(Options.Database))
            .Append("&default_format=JSONEachRow&output_format_json_quote_64bit_integers=0");
        foreach (var p in parameters)
        {
            query.Append("&param_").Append(Uri.EscapeDataString(p.Name)).Append('=').Append(Uri.EscapeDataString(p.Value));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "/" + query))
        {
            Content = new StringContent(sql, Encoding.UTF8, new MediaTypeHeaderValue("text/plain")),
        };
        request.Headers.TryAddWithoutValidation("X-ClickHouse-User", Options.User);
        request.Headers.TryAddWithoutValidation("X-ClickHouse-Key", Options.Password);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Options.QueryTimeout);
        string body;
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                // Không đưa thông báo lỗi của ClickHouse (có thể chứa câu truy vấn) ra phản hồi; chỉ ghi nhật ký kỹ thuật.
                LogQueryFailed(logger, (int)response.StatusCode, Truncate(body));
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo tạm thời không phản hồi.");
            }
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo tạm thời không phản hồi.", innerException: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo phản hồi quá thời gian chờ.", innerException: ex);
        }

        var rows = new List<JsonElement>();
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var document = JsonDocument.Parse(line);
            rows.Add(document.RootElement.Clone());
        }

        return rows;
    }

    /// <summary>Kiểm kết nối (readyz).</summary>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            var rows = await QueryAsync("SELECT 1 AS ok", [], cancellationToken);
            return rows.Count == 1;
        }
        catch (GdddException)
        {
            return false;
        }
    }

    private static string Truncate(string value) => value.Length <= 500 ? value : value[..500];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Truy vấn ClickHouse lỗi HTTP {Status}: {Body}")]
    private static partial void LogQueryFailed(ILogger logger, int status, string body);
}

/// <summary>Đọc giá trị cột của một dòng JSONEachRow.</summary>
internal static class Row
{
    public static string Str(this JsonElement row, string name) => row.GetProperty(name).GetString() ?? string.Empty;

    public static string? NStr(this JsonElement row, string name) =>
        row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static long Long(this JsonElement row, string name) => row.NLong(name) ?? 0;

    public static long? NLong(this JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetInt64(out var l) ? l : (long)Math.Round(v.GetDouble()),
            JsonValueKind.String => long.Parse(v.GetString()!, CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    public static decimal Dec(this JsonElement row, string name)
    {
        var v = row.GetProperty(name);
        return v.ValueKind == JsonValueKind.String ? decimal.Parse(v.GetString()!, CultureInfo.InvariantCulture) : v.GetDecimal();
    }

    public static Guid? NGuid(this JsonElement row, string name) =>
        row.NStr(name) is { } s && Guid.TryParse(s, out var g) && g != Guid.Empty ? g : null;

    public static DateTimeOffset? NTime(this JsonElement row, string name) =>
        row.NStr(name) is { } s
            ? DateTimeOffset.ParseExact(s, ["yyyy-MM-dd HH:mm:ss.FFFFFF", "yyyy-MM-dd HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            : null;
}
