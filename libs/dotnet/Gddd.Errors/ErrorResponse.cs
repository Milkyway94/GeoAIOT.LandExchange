using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gddd.Errors;

/// <summary>Một lỗi chi tiết theo trường (docs/04 mục 1.4, mảng <c>details</c>).</summary>
/// <param name="Field">Tên trường.</param>
/// <param name="Issue">Mã vấn đề, ví dụ <c>current_state_not_allowed</c>.</param>
/// <param name="Value">Giá trị liên quan; không đưa dữ liệu cá nhân vào đây.</param>
public sealed record ErrorDetail(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("issue")] string Issue,
    [property: JsonPropertyName("value")] JsonElement? Value = null);

/// <summary>Thân lỗi trong vỏ <c>{"error": {...}}</c> (docs/04 mục 1.4, contracts/openapi/common.yaml ErrorEnvelope).</summary>
public sealed record ErrorBody
{
    /// <summary>Mã lỗi theo docs/04 mục 1.5.</summary>
    [JsonPropertyName("code")]
    public required string Code { get; init; }

    /// <summary>Câu tiếng Việt hiển thị được.</summary>
    [JsonPropertyName("message")]
    public required string Message { get; init; }

    /// <summary>Lỗi theo trường.</summary>
    [JsonPropertyName("details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ErrorDetail>? Details { get; init; }

    /// <summary>Mã truy vết (X-Request-Id).</summary>
    [JsonPropertyName("request_id")]
    public required string RequestId { get; init; }

    /// <summary>Thời điểm, RFC 3339 có múi giờ, giờ hiển thị Asia/Ho_Chi_Minh.</summary>
    [JsonPropertyName("occurred_at")]
    public required string OccurredAt { get; init; }

    /// <summary>Đường dẫn mô tả mã lỗi.</summary>
    [JsonPropertyName("doc_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DocUrl { get; init; }

    /// <summary>Nguyên văn lý do do cơ sở dữ liệu trả về (QT-ER1).</summary>
    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }
}

/// <summary>Vỏ phản hồi lỗi chuẩn: <c>{"error": {...}}</c>.</summary>
/// <param name="Error">Thân lỗi.</param>
public sealed record ErrorResponse([property: JsonPropertyName("error")] ErrorBody Error);

/// <summary>Bộ tuần tự hoá sinh sẵn cho phản hồi lỗi (tương thích NativeAOT).</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(ErrorResponse))]
public sealed partial class ErrorJsonContext : JsonSerializerContext;
