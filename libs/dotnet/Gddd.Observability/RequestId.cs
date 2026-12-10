using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using OpenTelemetry;

namespace Gddd.Observability;

/// <summary>
/// Mã truy vết của yêu cầu (X-Request-Id, docs/04 mục 1.8): client tự sinh thì dùng lại, không có thì
/// server sinh. Giá trị đi qua lời gọi HTTP và gRPC ra ngoài bằng W3C baggage <c>request_id</c>, vào
/// <see cref="HttpContext.TraceIdentifier"/> (Gddd.Errors đọc để ghi vào phản hồi lỗi), vào thẻ của
/// span, và vào phạm vi nhật ký.
/// </summary>
public static partial class RequestId
{
    /// <summary>Header HTTP.</summary>
    public const string HeaderName = "X-Request-Id";

    /// <summary>Khoá baggage, thẻ span và thuộc tính nhật ký.</summary>
    public const string Key = "request_id";

    /// <summary>Độ dài tối đa chấp nhận từ client (ULID 26 ký tự, UUID 36 ký tự).</summary>
    public const int MaxLength = 64;

    /// <summary>Mã truy vết hiện hành: baggage, rồi thẻ của span hiện hành.</summary>
    public static string? Current =>
        Baggage.Current.GetBaggage(Key) ?? Activity.Current?.GetBaggageItem(Key) ?? Activity.Current?.GetTagItem(Key) as string;

    /// <summary>Giá trị từ client có dùng lại được không (ký tự an toàn, độ dài giới hạn).</summary>
    public static bool IsAcceptable(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxLength && SafePattern().IsMatch(value);

    /// <summary>Sinh mã mới (UUID v7, 32 ký tự hex).</summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");

    /// <summary>Đặt mã truy vết cho luồng xử lý hiện hành (baggage và span), dùng ở consumer hoặc job.</summary>
    public static void SetCurrent(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        Baggage.SetBaggage(Key, requestId);
        Activity.Current?.SetTag(Key, requestId);
        Activity.Current?.SetBaggage(Key, requestId);
    }

    [GeneratedRegex("^[A-Za-z0-9._:-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafePattern();
}

/// <summary>Middleware gán và lan truyền X-Request-Id.</summary>
public sealed class RequestIdMiddleware(RequestDelegate next, ILogger<RequestIdMiddleware> logger)
{
    /// <summary>Xử lý một yêu cầu.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Thứ tự: header X-Request-Id (từ gateway, trình duyệt); baggage request_id do service gọi
        // trước truyền qua HTTP hoặc gRPC; không có thì sinh mới.
        var incoming = context.Request.Headers[RequestId.HeaderName].ToString();
        var fromBaggage = Baggage.Current.GetBaggage(RequestId.Key);
        var requestId = RequestId.IsAcceptable(incoming) ? incoming
            : RequestId.IsAcceptable(fromBaggage) ? fromBaggage!
            : RequestId.NewId();

        context.TraceIdentifier = requestId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[RequestId.HeaderName] = requestId;
            return Task.CompletedTask;
        });
        RequestId.SetCurrent(requestId);

        using (logger.BeginScope(new KeyValuePair<string, object>[] { new(RequestId.Key, requestId) }))
        {
            await next(context).ConfigureAwait(false);
        }
    }
}
