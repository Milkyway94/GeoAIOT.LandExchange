using Gddd.Errors;
using Gddd.Transaction.V1;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Transaction.Application;

namespace Transaction.Api.Grpc;

/// <summary>
/// gddd.transaction.v1.SettingService (task T2.C5, contracts/proto/gddd/transaction/v1/setting_service.proto): service khác
/// đọc giá trị hiện hành của khoá trong transaction.system_setting (ví dụ identity-service đọc access_review_months,
/// reminder_before_hours). Chỉ đọc; khoá không có thì vắng mặt trong phản hồi, không lỗi. Danh sách khoá rỗng:
/// INVALID_ARGUMENT. Lời gọi chạy dưới tài khoản dịch vụ (InternalCallInterceptor).
/// </summary>
public sealed class SettingGrpcService(ITransactionDb db) : SettingService.SettingServiceBase
{
    /// <summary>Số khoá tối đa một lời gọi (giới hạn kích thước truy vấn; system_setting có vài chục khoá).</summary>
    public const int MaxKeys = 200;

    /// <inheritdoc />
    public override async Task<GetSettingsResponse> GetSettings(GetSettingsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (request.Keys.Count == 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("keys", "required")]);
        }

        if (request.Keys.Count > MaxKeys)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("keys", "too_many")]);
        }

        if (request.Keys.Any(string.IsNullOrWhiteSpace))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("keys", "invalid")]);
        }

        var keys = request.Keys.Distinct(StringComparer.Ordinal).ToArray();
        var rows = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).OrderBy(s => s.Key).ToListAsync(context.CancellationToken);
        var response = new GetSettingsResponse();
        response.Settings.AddRange(rows.Select(r => new Setting
        {
            Key = r.Key,
            ValueJson = r.Value,
            ValueType = r.ValueType,
            Version = r.Version,
            UpdatedAt = Timestamp.FromDateTimeOffset(r.UpdatedAt),
        }));
        return response;
    }
}
