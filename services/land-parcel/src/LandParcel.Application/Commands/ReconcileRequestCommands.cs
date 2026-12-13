using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Signing;

namespace LandParcel.Application.Commands;

/// <summary>Thân POST /me/parcels/reconcile-request đã kiểm.</summary>
/// <param name="CertificateNo">certificate_no (đã bỏ khoảng trắng hai đầu).</param>
/// <param name="MapSheetNo">map_sheet_no.</param>
/// <param name="ParcelNo">parcel_no.</param>
/// <param name="AdminUnitCode">admin_unit_code (phường, xã đang hiệu lực).</param>
/// <param name="Note">note.</param>
public sealed record ReconcileRequestInput(string CertificateNo, string? MapSheetNo, string? ParcelNo, string? AdminUnitCode, string? Note);

/// <summary>Phản hồi của POST /me/parcels/reconcile-request.</summary>
/// <param name="RequestId">request_id do land-parcel-service cấp (sync_error_queue.reconcile_request_id).</param>
/// <param name="Status">Giá trị sync_error_status của mục chờ.</param>
public sealed record ReconcileRequestResultDto(Guid RequestId, string Status);

/// <summary>Kết quả gửi yêu cầu đối chiếu.</summary>
/// <param name="Result">Phản hồi.</param>
/// <param name="Replayed">Phát lại lần gọi trước cùng Idempotency-Key.</param>
public sealed record ReconcileRequestOutcome(ReconcileRequestResultDto Result, bool Replayed);

/// <summary>Kết quả ghi mục chờ ở hàng đợi của integration-gateway (QueueReconcileRequestResponse).</summary>
/// <param name="Status">sync_error_status của mục.</param>
/// <param name="Replayed">Mục đã có từ lần gọi trước cùng request_id (<c>created = false</c>).</param>
public sealed record ReconcileQueueResult(string Status, bool Replayed);

/// <summary>
/// Ghi một mục e_cert_not_found vào hàng chờ đối chiếu (sync_error_queue) qua gRPC
/// <c>IlisService.QueueReconcileRequest</c> của integration-gateway (docs/04 QT-P5). svc_land_parcel chỉ có quyền
/// SELECT trên bảng này (db/land_parcel V003). Chỉ trả kết quả khi gateway xác nhận mục đã vào hàng đợi; cùng
/// requestId mà khác <c>payloadSha256</c> hoặc khác công dân thì 409 IDEMPOTENCY_KEY_REUSED; gateway không phản
/// hồi thì 502 INTEGRATION_UNAVAILABLE.
/// </summary>
public interface IReconcileRequestSink
{
    /// <summary>Ghi mục chờ; <paramref name="payloadSha256"/> đúng 32 byte.</summary>
    Task<ReconcileQueueResult> EnqueueAsync(
        Guid requestId, Guid citizenId, ReconcileRequestInput input, byte[] payloadSha256, CancellationToken cancellationToken);
}

/// <summary>
/// Công dân không thấy thửa của mình gửi yêu cầu đối chiếu Giấy chứng nhận (POST /me/parcels/reconcile-request,
/// task T2.C3). Không gọi iLIS đồng bộ, không ghi về iLIS (ràng buộc 3); không nhận giấy tờ nhân thân (ràng buộc 8).
/// </summary>
public sealed class ReconcileRequestCommands(ActorContext actor, ICatalogProvider catalogProvider, IReconcileRequestSink queue)
{
    /// <summary>note.maxLength của hợp đồng.</summary>
    public const int MaxNoteLength = 1000;

    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    {
        "certificate_no", "map_sheet_no", "parcel_no", "admin_unit_code", "note",
    };

    /// <summary>request_id ứng với một Idempotency-Key của một công dân.</summary>
    public static Guid IdFor(Guid citizenId, string idempotencyKey) =>
        DeterministicIds.From("parcel.reconcile_request/" + citizenId.ToString("D") + "/" + idempotencyKey);

    /// <summary>Kiểm thân rồi ghi mục chờ.</summary>
    public async Task<ReconcileRequestOutcome> SubmitAsync(JsonObject body, string idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        var citizenId = actor.RequireCitizenId();
        var input = Parse(body);
        if (input.AdminUnitCode is { } code)
        {
            // Chỉ nhận phường, xã đang hiệu lực (không có cấp huyện); địa chỉ cũ ghi ở note.
            var catalog = await catalogProvider.GetAsync(cancellationToken);
            if (!catalog.Units.TryGetValue(code, out var unit) || unit.ValidTo is not null)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("admin_unit_code", "unknown_value")]);
            }
        }

        var requestId = IdFor(citizenId, idempotencyKey.Trim());
        var result = await queue.EnqueueAsync(requestId, citizenId, input, PayloadSha256(input), cancellationToken);
        return new ReconcileRequestOutcome(new ReconcileRequestResultDto(requestId, result.Status), result.Replayed);
    }

    /// <summary>Đọc thân theo lược đồ (additionalProperties false, certificate_no bắt buộc).</summary>
    public static ReconcileRequestInput Parse(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var errors = new List<ErrorDetail>();
        foreach (var (name, _) in body)
        {
            if (!Fields.Contains(name))
            {
                errors.Add(new ErrorDetail(name, "unknown_field"));
            }
        }

        var certificateNo = Text(body, "certificate_no", errors);
        if (string.IsNullOrWhiteSpace(certificateNo))
        {
            errors.Add(new ErrorDetail("certificate_no", "required"));
        }

        var note = Text(body, "note", errors);
        if (note is { Length: > MaxNoteLength })
        {
            errors.Add(new ErrorDetail("note", "max_length_1000"));
        }

        var input = new ReconcileRequestInput(
            certificateNo?.Trim() ?? string.Empty,
            Optional(Text(body, "map_sheet_no", errors)),
            Optional(Text(body, "parcel_no", errors)),
            Optional(Text(body, "admin_unit_code", errors)),
            Optional(note));
        return errors.Count > 0 ? throw new GdddException(ErrorCodes.ValidationFailed, details: errors) : input;
    }

    /// <summary>
    /// SHA-256 của thân yêu cầu đã kiểm, dạng chuẩn RFC 8785 (JCS của <c>Gddd.Signing</c>, docs/04 QT-P5): khoá
    /// <c>certificate_no</c> và các trường tuỳ chọn có giá trị (đã bỏ khoảng trắng hai đầu; trường không khai thì
    /// vắng mặt). Để bên giữ hàng đợi phân biệt gửi lại cùng nội dung với dùng lại khoá cho nội dung khác.
    /// </summary>
    public static byte[] PayloadSha256(ReconcileRequestInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var payload = new JsonObject { ["certificate_no"] = input.CertificateNo };
        AddIfPresent(payload, "map_sheet_no", input.MapSheetNo);
        AddIfPresent(payload, "parcel_no", input.ParcelNo);
        AddIfPresent(payload, "admin_unit_code", input.AdminUnitCode);
        AddIfPresent(payload, "note", input.Note);
        return SHA256.HashData(JsonCanonicalizer.Canonicalize(payload));
    }

    private static void AddIfPresent(JsonObject payload, string name, string? value)
    {
        if (value is not null)
        {
            payload[name] = value;
        }
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Text(JsonObject body, string field, List<ErrorDetail> errors)
    {
        switch (body[field])
        {
            case null:
                return null;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                return v.GetValue<string>();
            default:
                errors.Add(new ErrorDetail(field, "must_be_string"));
                return null;
        }
    }
}
