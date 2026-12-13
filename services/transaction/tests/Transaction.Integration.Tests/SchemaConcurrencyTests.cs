using System.Text;
using Gddd.Outbox;
using Xunit.Sdk;

namespace Transaction.Integration.Tests;

/// <summary>
/// Hồi quy G12 (cùng lỗi T2.7f ở land-parcel): kiểm schema sự kiện và lược đồ OpenAPI gọi đồng thời từ nhiều luồng
/// phải cho cùng kết quả như gọi tuần tự, và không được nới phép kiểm. Mọi mã trong sự kiện mẫu là dữ liệu giả lập.
/// </summary>
public sealed class SchemaConcurrencyTests
{
    private const int Calls = 64;
    private const int Parallelism = 16;
    private const string Schema = "schemas/parcel.unlocked.v1.schema.json";

    private static byte[] ParcelUnlocked(string eventId, string? extraEnvelopeField = null) => Encoding.UTF8.GetBytes(
        "{\"event_id\":\"" + eventId + "\",\"event_name\":\"parcel.unlocked\",\"event_version\":1," +
        "\"occurred_at\":\"2026-12-13T10:00:00+07:00\",\"aggregate_type\":\"land_parcel\"," +
        "\"aggregate_id\":\"0190a0b0-0000-7000-8000-000000000002\"," +
        "\"actor\":{\"kind\":\"system\",\"id\":null,\"label\":\"Hệ thống\"},\"request_id\":null," +
        (extraEnvelopeField is null ? string.Empty : "\"" + extraEnvelopeField + "\":1,") +
        "\"payload\":{\"parcel_id\":\"0190a0b0-0000-7000-8000-000000000002\"," +
        "\"resolved_by\":\"0190a0b0-0000-7000-8000-000000000003\"}}");

    private static string ErrorBody(string occurredAt) =>
        "{\"error\":{\"code\":\"CASE_NOT_FOUND\",\"message\":\"Không tìm thấy.\",\"request_id\":\"req-gia-lap\"," +
        "\"occurred_at\":\"" + occurredAt + "\"}}";

    private static bool IsValidEvent(byte[] json)
    {
        try
        {
            EventSchemas.AssertValid(new OutboundEvent(Guid.Empty, "gia-lap", "gia-lap", json, new Dictionary<string, string>
            {
                [EventEnvelope.EventNameHeader] = "parcel.unlocked",
                [EventEnvelope.EventVersionHeader] = "1",
            }));
            return true;
        }
        catch (TrueException)
        {
            return false;
        }
    }

    [Fact]
    public void Valid_event_passes_on_every_concurrent_call()
    {
        var json = ParcelUnlocked("0190a0b0-0000-7000-8000-000000000001");
        var failures = 0;
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, _ =>
        {
            if (!IsValidEvent(json))
            {
                Interlocked.Increment(ref failures);
            }
        });

        Assert.Equal(0, failures);
    }

    [Fact]
    public void Invalid_events_fail_on_every_concurrent_call()
    {
        var badUuid = ParcelUnlocked("0190A0B0-0000-7000-8000-000000000001");
        var unknownField = ParcelUnlocked("0190a0b0-0000-7000-8000-000000000001", "unexpected_field");
        var failures = 0;
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, i =>
        {
            if (!IsValidEvent(i % 2 == 0 ? badUuid : unknownField))
            {
                Interlocked.Increment(ref failures);
            }
        });

        Assert.Equal(Calls, failures);
    }

    [Fact]
    public void Error_envelope_check_is_stable_on_concurrent_calls()
    {
        var valid = ErrorBody("2026-12-13T10:00:00+07:00");
        var invalid = ErrorBody("khong-phai-thoi-diem");
        var failures = 0;
        Parallel.For(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, i =>
        {
            if (i % 2 == 0)
            {
                OpenApiContract.AssertError(valid, "CASE_NOT_FOUND");
                return;
            }

            try
            {
                OpenApiContract.AssertError(invalid, "CASE_NOT_FOUND");
            }
            catch (TrueException)
            {
                Interlocked.Increment(ref failures);
            }
        });

        Assert.Equal(Calls / 2, failures);
    }
}
