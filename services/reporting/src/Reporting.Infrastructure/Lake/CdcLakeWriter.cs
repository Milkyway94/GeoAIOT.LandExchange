using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Confluent.Kafka;
using Gddd.Reporting.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Reporting.Infrastructure.Lake;

/// <summary>Cấu hình bộ ghi Data Lake (mục <c>Reporting:Lake</c>).</summary>
public sealed class LakeOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Reporting:Lake";

    /// <summary>Bật bộ ghi.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Kafka; trống thì dùng Gddd:Outbox:BootstrapServers.</summary>
    public string BootstrapServers { get; set; } = string.Empty;

    /// <summary>Nhóm tiêu thụ.</summary>
    public string GroupId { get; set; } = "reporting-service.lake";

    /// <summary>
    /// Topic CDC theo dõi: <c>gddd.&lt;schema&gt;.&lt;table&gt;</c> của bốn schema có bảng trong publication
    /// gddd_cdc_publication (db/common/migrations/V003__cdc.sql). Không gồm <c>gddd.domain.*</c> (sự kiện nghiệp vụ).
    /// </summary>
    public string TopicPattern { get; set; } = CdcLakeFormat.DefaultTopicPattern;

    /// <summary>Số thông điệp tối đa một lần ghi.</summary>
    public int BatchSize { get; set; } = 1000;

    /// <summary>Thời gian tối đa giữ thông điệp trước khi ghi.</summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Chờ trước khi thử lại khi kho tệp hoặc Kafka lỗi.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>Một thông điệp CDC đã nhận.</summary>
/// <param name="Topic">Topic.</param>
/// <param name="Partition">Phân vùng.</param>
/// <param name="Offset">Offset.</param>
/// <param name="Timestamp">Mốc thời gian của Kafka.</param>
/// <param name="Key">Khoá (JSON của Debezium), có thể null.</param>
/// <param name="Value">Giá trị (JSON của Debezium), null với tombstone.</param>
public sealed record CdcMessage(string Topic, int Partition, long Offset, DateTimeOffset Timestamp, byte[]? Key, byte[]? Value);

/// <summary>
/// Định dạng tệp trong Data Lake: mỗi tệp NDJSON gồm thông điệp liên tiếp của một phân vùng một topic, khoá đối tượng
/// <c>cdc/&lt;topic&gt;/yyyy/MM/dd/p&lt;partition&gt;-o&lt;offset đầu&gt;-&lt;offset cuối&gt;.ndjson</c> (ngày theo giờ UTC của
/// thông điệp đầu). Giao nhận at-least-once: ghi lại một đoạn offset đã ghi sinh tệp trùng nội dung; dbt khử trùng theo
/// (topic, khoá chính, lsn) như docs/05 mục 5.15 yêu cầu.
/// </summary>
public static partial class CdcLakeFormat
{
    /// <summary>Mẫu topic mặc định.</summary>
    public const string DefaultTopicPattern = "^gddd\\.(shared|land_parcel|transaction|identity)\\.[a-z_]+$";

    /// <summary>Tiền tố khoá đối tượng.</summary>
    public const string Prefix = "cdc/";

    /// <summary>Khoá đối tượng của một đoạn thông điệp cùng topic, cùng phân vùng.</summary>
    public static string ObjectKey(IReadOnlyList<CdcMessage> segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var first = segment[0];
        var last = segment[^1];
        if (!SafeTopic().IsMatch(first.Topic))
        {
            throw new ArgumentException("Tên topic không hợp lệ cho khoá đối tượng.", nameof(segment));
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"{Prefix}{first.Topic}/{first.Timestamp.UtcDateTime:yyyy/MM/dd}/p{first.Partition}-o{first.Offset:D20}-{last.Offset:D20}.ndjson");
    }

    /// <summary>Nội dung NDJSON: mỗi dòng <c>{"topic","partition","offset","kafka_ts","key","value"}</c>, key, value giữ nguyên JSON.</summary>
    public static byte[] Serialize(IReadOnlyList<CdcMessage> segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        using var stream = new MemoryStream();
        foreach (var message in segment)
        {
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("topic", message.Topic);
                writer.WriteNumber("partition", message.Partition);
                writer.WriteNumber("offset", message.Offset);
                writer.WriteString("kafka_ts", message.Timestamp.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
                WriteJson(writer, "key", message.Key);
                WriteJson(writer, "value", message.Value);
                writer.WriteEndObject();
            }

            stream.WriteByte((byte)'\n');
        }

        return stream.ToArray();
    }

    /// <summary>Tách lô theo (topic, phân vùng), giữ thứ tự offset.</summary>
    public static IEnumerable<IReadOnlyList<CdcMessage>> Segments(IEnumerable<CdcMessage> batch) =>
        batch.GroupBy(m => (m.Topic, m.Partition)).Select(g => (IReadOnlyList<CdcMessage>)[.. g.OrderBy(m => m.Offset)]);

    private static void WriteJson(Utf8JsonWriter writer, string name, byte[]? json)
    {
        if (json is null || json.Length == 0)
        {
            writer.WriteNull(name);
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            writer.WritePropertyName(name);
            document.WriteTo(writer);
        }
        catch (JsonException)
        {
            // Không phải JSON (cấu hình converter sai): giữ dạng chuỗi để không mất dữ liệu; dbt bỏ qua dòng này.
            writer.WriteString(name, Encoding.UTF8.GetString(json));
        }
    }

    [GeneratedRegex("^[a-z0-9_.]+$")]
    private static partial Regex SafeTopic();
}

/// <summary>
/// Bước Kafka → Data Lake của đường ETL (docs/03 mục 14.1: "reporting-service sở hữu bước ETL"): đọc topic CDC của
/// Debezium, ghi theo lô vào MinIO, chỉ commit offset sau khi mọi tệp của lô đã ghi xong. Không ghi lại vào PostgreSQL,
/// không ra quyết định nghiệp vụ nào từ luồng này (docs/05 mục 5.15 cdc_not_a_source).
/// </summary>
public sealed partial class CdcLakeWriter(
    IOptions<LakeOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    LakeBucket lake,
    TimeProvider time,
    ILogger<CdcLakeWriter> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        options.Value.Enabled ? Task.Run(() => RunAsync(stoppingToken), stoppingToken) : Task.CompletedTask;

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        var config = new ConsumerConfig
        {
            BootstrapServers = string.IsNullOrWhiteSpace(o.BootstrapServers) ? outboxOptions.Value.BootstrapServers : o.BootstrapServers,
            GroupId = o.GroupId,
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            TopicMetadataRefreshIntervalMs = 60_000,
        };
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await lake.Bucket.EnsureAsync(stoppingToken);
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogStorageUnavailable(logger, ex);
                await Task.Delay(o.RetryDelay, time, stoppingToken);
            }
        }

        using var consumer = new ConsumerBuilder<byte[]?, byte[]?>(config).Build();
        consumer.Subscribe(o.TopicPattern);
        var batch = new List<CdcMessage>();
        var batchStarted = time.GetUtcNow();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<byte[]?, byte[]?>? result = null;
                try
                {
                    result = consumer.Consume(TimeSpan.FromSeconds(1));
                }
                catch (ConsumeException ex)
                {
                    LogConsumeError(logger, ex.Error.Reason);
                    await Task.Delay(o.RetryDelay, time, stoppingToken);
                }

                if (result?.Message is { } message && !result.IsPartitionEOF)
                {
                    if (batch.Count == 0)
                    {
                        batchStarted = time.GetUtcNow();
                    }

                    batch.Add(new CdcMessage(result.Topic, result.Partition.Value, result.Offset.Value, message.Timestamp.UtcDateTime, message.Key, message.Value));
                }

                if (batch.Count > 0 && (batch.Count >= o.BatchSize || time.GetUtcNow() - batchStarted >= o.FlushInterval))
                {
                    await FlushAsync(consumer, batch, stoppingToken);
                    batch.Clear();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task FlushAsync(IConsumer<byte[]?, byte[]?> consumer, List<CdcMessage> batch, CancellationToken stoppingToken)
    {
        var segments = CdcLakeFormat.Segments(batch).ToList();
        while (true)
        {
            try
            {
                foreach (var segment in segments)
                {
                    // Đã có tệp cùng khoá: cùng đoạn offset đã ghi ở lần trước (chưa kịp commit), bỏ qua.
                    _ = await lake.Bucket.PutIfAbsentAsync(CdcLakeFormat.ObjectKey(segment), CdcLakeFormat.Serialize(segment), "application/x-ndjson", stoppingToken);
                }

                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogStorageUnavailable(logger, ex);
                await Task.Delay(options.Value.RetryDelay, time, stoppingToken);
            }
        }

        consumer.Commit([.. segments.Select(s => new TopicPartitionOffset(s[0].Topic, new Partition(s[0].Partition), new Offset(s[^1].Offset + 1)))]);
        LogFlushed(logger, batch.Count, segments.Count);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lỗi đọc topic CDC: {Reason}")]
    private static partial void LogConsumeError(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kho Data Lake chưa ghi được; thử lại")]
    private static partial void LogStorageUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Đã ghi {Count} thông điệp CDC vào Data Lake ({Files} tệp)")]
    private static partial void LogFlushed(ILogger logger, int count, int files);
}
