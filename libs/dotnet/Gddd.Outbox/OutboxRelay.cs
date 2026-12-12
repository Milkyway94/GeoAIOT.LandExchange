using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Outbox;

/// <summary>
/// Bộ phát outbox: đọc các dòng chưa phát của outbox_event, đẩy Kafka, đánh dấu published_at.
/// <list type="bullet">
/// <item>Mỗi lượt chạy trong một giao dịch có khoá tư vấn <c>pg_try_advisory_xact_lock</c> theo tên
/// bảng: nhiều bản của cùng service chạy song song thì chỉ một bản phát trong một lượt (docs/02 mục
/// 3.1: job chạy trên nhiều bản phải chọn một bản), nên không phát trùng và giữ thứ tự.</item>
/// <item>Đọc theo created_at, id. Một dòng phát lỗi thì các dòng sau cùng khoá phân vùng trong lượt
/// đó dừng lại, giữ thứ tự theo bản ghi gốc.</item>
/// <item>Không bao giờ bỏ một sự kiện: lỗi chỉ tăng publish_attempts và ghi last_error, lượt sau
/// thử lại. Không có số lần thử tối đa — sự kiện kiểm toán không được mất (ràng buộc 6).</item>
/// </list>
/// </summary>
public sealed partial class OutboxRelay<TContext>(
    IServiceScopeFactory scopeFactory,
    IEventPublisher publisher,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxRelay<TContext>> logger)
    where TContext : DbContext
{
    /// <summary>Nguồn hoạt động truy vết của bộ phát.</summary>
    public static readonly ActivitySource ActivitySource = new("Gddd.Outbox");

    /// <summary>Chạy một lượt phát; trả số sự kiện đã phát thành công.</summary>
    public async Task<int> RelayOnceAsync(CancellationToken cancellationToken)
    {
        var scope = scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<TContext>();
            var table = QualifiedTableName(db);

            var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var locked = await db.Database
                    .SqlQueryRaw<bool>("SELECT pg_try_advisory_xact_lock(hashtext({0})) AS \"Value\"", table)
                    .SingleAsync(cancellationToken).ConfigureAwait(false);
                if (!locked)
                {
                    return 0;
                }

                // Tên bảng lấy từ mô hình EF (không từ đầu vào) và đã đặt trong nháy kép; kích thước lô là tham số.
#pragma warning disable EF1003
                var batch = await db.Set<OutboxMessage>()
                    .FromSqlRaw(
                        "SELECT * FROM " + table + " WHERE published_at IS NULL ORDER BY created_at, id LIMIT {0} FOR UPDATE",
                        options.Value.BatchSize)
                    .ToListAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore EF1003

                var published = await PublishBatchAsync(batch, cancellationToken).ConfigureAwait(false);

                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return published;
            }
        }
    }

    private async Task<int> PublishBatchAsync(List<OutboxMessage> batch, CancellationToken cancellationToken)
    {
        var blockedKeys = new HashSet<string>(StringComparer.Ordinal);
        var published = 0;
        foreach (var message in batch)
        {
            var definition = EventCatalog.Get(message.EventName);
            var key = definition.KafkaTopic + "|" + EventEnvelope.PartitionKey(message);
            if (blockedKeys.Contains(key))
            {
                continue;
            }

            // Hoạt động phát là con của ngữ cảnh yêu cầu gốc đã lưu (nếu có), để chặng phát nằm trong cùng
            // chuỗi truy vết. Header traceparent vẫn là giá trị đã lưu (EventEnvelope.ToOutbound).
            ActivityContext.TryParse(message.TraceParent, null, isRemote: true, out var parent);
            using var activity = ActivitySource.StartActivity("outbox publish " + definition.KafkaTopic, ActivityKind.Producer, parent);
            activity?.SetTag("messaging.system", "kafka");
            activity?.SetTag("messaging.destination.name", definition.KafkaTopic);
            activity?.SetTag("messaging.message.id", message.Id.ToString("D"));
            if (message.RequestId is not null)
            {
                activity?.SetTag("request_id", message.RequestId);
            }

            try
            {
                var outbound = EventEnvelope.ToOutbound(message);
                await publisher.PublishAsync(outbound, cancellationToken).ConfigureAwait(false);
                message.MarkPublished(timeProvider.GetUtcNow());
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.MarkFailed(ex.GetType().Name + ": " + ex.Message);
                blockedKeys.Add(key);
                activity?.SetStatus(ActivityStatusCode.Error);
                LogPublishFailed(logger, message.Id, message.EventName, message.PublishAttempts);
            }
        }

        return published;
    }

    private static string QualifiedTableName(DbContext db)
    {
        IEntityType entity = db.Model.FindEntityType(typeof(OutboxMessage))
            ?? throw new InvalidOperationException("DbContext chưa gọi ConfigureOutbox.");
        var schema = entity.GetSchema();
        var name = entity.GetTableName() ?? OutboxDefaults.TableName;
        return schema is null ? Quote(name) : Quote(schema) + "." + Quote(name);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Phát sự kiện {EventId} ({EventName}) thất bại, lần thử {Attempts}; sẽ thử lại ở lượt sau")]
    private static partial void LogPublishFailed(ILogger logger, Guid eventId, string eventName, short attempts);
}

/// <summary>Chạy <see cref="OutboxRelay{TContext}"/> liên tục trong nền.</summary>
public sealed partial class OutboxRelayHostedService<TContext>(
    OutboxRelay<TContext> relay,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxRelayHostedService<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            int published;
            try
            {
                published = await relay.RelayOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRelayFailed(logger, ex);
                published = 0;
            }

            if (published < options.Value.BatchSize)
            {
                try
                {
                    await Task.Delay(options.Value.PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Lượt phát outbox lỗi; thử lại ở lượt sau")]
    private static partial void LogRelayFailed(ILogger logger, Exception exception);
}

/// <summary>Đăng ký outbox.</summary>
public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký bộ phát outbox cho <typeparamref name="TContext"/> (đã đăng ký sẵn trong DI) và producer
    /// Kafka. Cấu hình ở mục <see cref="OutboxOptions.SectionName"/>.
    /// </summary>
    public static IServiceCollection AddGdddOutbox<TContext>(this IServiceCollection services, Action<OutboxOptions> configure)
        where TContext : DbContext
    {
        services.Configure(configure);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IEventPublisher, KafkaEventPublisher>();
        services.AddSingleton<OutboxRelay<TContext>>();
        services.AddHostedService<OutboxRelayHostedService<TContext>>();
        return services;
    }
}
