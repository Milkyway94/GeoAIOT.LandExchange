using System.Globalization;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Transaction.Infrastructure.Messaging;

/// <summary>
/// Danh sách sid phiên cán bộ đã thu hồi (QT-SS7): khoá theo sid, giữ tới revoked_until. Kiểm trước khi gọi
/// identity-service; kiểm session_active của identity-service vẫn giữ nguyên làm lớp thứ hai.
/// CẦN CHỐT: T2.6-IDEMPOTENCY-STORE — bộ nhớ đệm phân tán là Redis khi chạy nhiều bản (cả nhóm tiêu thụ dùng chung một
/// danh sách); hiện là bộ nhớ trong tiến trình, chạy nhiều bản thì bản không nhận sự kiện vẫn được identity-service chặn.
/// </summary>
public sealed class SessionRevocationList(IDistributedCache cache, TimeProvider time)
{
    private static readonly byte[] Marker = [1];

    /// <summary>sid đang trong danh sách thu hồi.</summary>
    public async Task<bool> IsRevokedAsync(string sid, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sid);
        return await cache.GetAsync(Key(sid), cancellationToken) is not null;
    }

    /// <summary>Thêm sid tới <paramref name="revokedUntil"/>; đã quá thời điểm đó thì bỏ qua (token đã hết hạn). Trả true khi đã thêm.</summary>
    public async Task<bool> RevokeAsync(string sid, DateTimeOffset revokedUntil, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sid);
        if (revokedUntil <= time.GetUtcNow())
        {
            return false;
        }

        await cache.SetAsync(Key(sid), Marker, new DistributedCacheEntryOptions { AbsoluteExpiration = revokedUntil }, cancellationToken);
        return true;
    }

    private static string Key(string sid) => "gddd.transaction.revoked_sid." + sid;
}

/// <summary>Xử lý security.session_revoked: thêm sid vào <see cref="SessionRevocationList"/>. Thêm lặp vô hại.</summary>
public sealed class SessionRevokedProcessor(SessionRevocationList revocations)
{
    /// <summary>Trả true khi đã thêm sid.</summary>
    public async Task<bool> HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventName != "security.session_revoked" || received.EventVersion != 1)
        {
            return false;
        }

        var sid = RestrictionEventProcessor.Str(received.Payload, "sid");
        var until = RestrictionEventProcessor.Str(received.Payload, "revoked_until");
        if (sid.Length == 0 || !DateTimeOffset.TryParse(until, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var revokedUntil))
        {
            return false;
        }

        return await revocations.RevokeAsync(sid, revokedUntil, cancellationToken);
    }
}

/// <summary>Tiêu thụ gddd.domain.security (security.session_revoked) cho <see cref="SessionRevokedProcessor"/>.</summary>
public sealed class SessionRevokedConsumer(
    SessionRevokedProcessor handler,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<SessionRevokedConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.security";

    /// <inheritdoc />
    protected override string GroupSuffix => "session-revoked";

    /// <inheritdoc />
    protected override Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken) =>
        handler.HandleAsync(received, cancellationToken);
}
