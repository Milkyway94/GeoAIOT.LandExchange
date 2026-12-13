using System.Text;
using Xunit.Sdk;

namespace LandParcel.IntegrationTests;

/// <summary>
/// Hồi quy G12 (báo cáo V2 lần 2): EventSchemas.AssertValid gọi đồng thời từ nhiều luồng phải cho cùng kết quả như
/// gọi tuần tự, và không được nới phép kiểm. Không cần container. Mọi mã trong sự kiện mẫu là dữ liệu giả lập.
/// </summary>
public sealed class EventSchemasConcurrencyTests
{
    private const int Calls = 64;
    private const int Parallelism = 16;

    private static byte[] ParcelUnlocked(string eventId, string? extraEnvelopeField = null) => Encoding.UTF8.GetBytes(
        "{\"event_id\":\"" + eventId + "\",\"event_name\":\"parcel.unlocked\",\"event_version\":1," +
        "\"occurred_at\":\"2026-12-13T10:00:00+07:00\",\"aggregate_type\":\"land_parcel\"," +
        "\"aggregate_id\":\"0190a0b0-0000-7000-8000-000000000002\"," +
        "\"actor\":{\"kind\":\"system\",\"id\":null,\"label\":\"Hệ thống\"},\"request_id\":null," +
        (extraEnvelopeField is null ? string.Empty : "\"" + extraEnvelopeField + "\":1,") +
        "\"payload\":{\"parcel_id\":\"0190a0b0-0000-7000-8000-000000000002\"," +
        "\"resolved_by\":\"0190a0b0-0000-7000-8000-000000000003\"}}");

    [Fact]
    public void Valid_event_passes_on_every_concurrent_call()
    {
        var json = ParcelUnlocked("0190a0b0-0000-7000-8000-000000000001");
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, _ => EventSchemas.AssertValid(json));
    }

    [Fact]
    public void Invalid_events_fail_on_every_concurrent_call()
    {
        var badUuid = ParcelUnlocked("0190A0B0-0000-7000-8000-000000000001");
        var unknownField = ParcelUnlocked("0190a0b0-0000-7000-8000-000000000001", "unexpected_field");
        var failures = 0;
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, i =>
        {
            try
            {
                EventSchemas.AssertValid(i % 2 == 0 ? badUuid : unknownField);
            }
            catch (TrueException)
            {
                Interlocked.Increment(ref failures);
            }
        });

        Assert.Equal(Calls, failures);
    }
}
