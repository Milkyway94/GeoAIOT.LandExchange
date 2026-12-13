using System.Text;

namespace Gddd.Outbox.Tests;

/// <summary>
/// Hồi quy G12 (báo cáo V2 lần 2) cho bộ kiểm schema của thư viện: EventSchemas.Evaluate gọi đồng thời từ nhiều luồng
/// phải cho cùng kết quả như gọi tuần tự, không nới phép kiểm. Không cần container. Mọi giá trị là dữ liệu giả lập.
/// </summary>
public sealed class EventSchemasConcurrencyTests
{
    private const int Calls = 64;
    private const int Parallelism = 16;
    private const string Envelope = "common/envelope.v1.schema.json";

    private static byte[] Sample(string eventId, string? extraField = null) => Encoding.UTF8.GetBytes(
        "{\"event_id\":\"" + eventId + "\",\"event_name\":\"case.created\",\"event_version\":1," +
        "\"occurred_at\":\"2026-12-13T10:00:00+07:00\",\"aggregate_type\":\"transaction_case\"," +
        "\"aggregate_id\":\"0193b7c2-0000-7000-8000-000000000002\"," +
        "\"actor\":{\"kind\":\"system\",\"id\":null,\"label\":\"Hệ thống\"},\"request_id\":null," +
        (extraField is null ? string.Empty : "\"" + extraField + "\":1,") +
        "\"payload\":{}}");

    [Fact]
    public void Valid_envelope_passes_on_every_concurrent_call()
    {
        var json = Sample("0193b7c2-0000-7000-8000-000000000001");
        var failures = 0;
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, _ =>
        {
            if (!EventSchemas.Evaluate(Envelope, json).IsValid)
            {
                Interlocked.Increment(ref failures);
            }
        });

        Assert.Equal(0, failures);
    }

    [Fact]
    public void Invalid_envelope_fails_on_every_concurrent_call()
    {
        var unknownField = Sample("0193b7c2-0000-7000-8000-000000000001", "unexpected_field");
        var passes = 0;
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, _ =>
        {
            if (EventSchemas.Evaluate(Envelope, unknownField).IsValid)
            {
                Interlocked.Increment(ref passes);
            }
        });

        Assert.Equal(0, passes);
    }
}
