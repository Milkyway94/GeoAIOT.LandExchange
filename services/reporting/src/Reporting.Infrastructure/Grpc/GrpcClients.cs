using System.Globalization;
using System.Text;
using System.Text.Json;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Identity.V1;
using Gddd.Reporting.Application;
using Gddd.Signing;
using Gddd.Transaction.V1;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Doc = Gddd.Document.V1;

namespace Gddd.Reporting.Infrastructure.Grpc;

/// <summary>Địa chỉ các service gRPC mà reporting-service gọi (mục <c>Gddd:Grpc</c>).</summary>
public sealed class GrpcEndpointsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Grpc";

    /// <summary>identity-service (AccessService).</summary>
    public Uri? IdentityService { get; set; }

    /// <summary>transaction-service (SettingService).</summary>
    public Uri? TransactionService { get; set; }

    /// <summary>document-service (DocumentService.VerifySignature).</summary>
    public Uri? DocumentService { get; set; }

    /// <summary>Thời gian chờ một lời gọi.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Ngữ cảnh truy cập của cán bộ đang gọi (đọc mỗi yêu cầu từ identity-service, AC-005).</summary>
/// <param name="Scope">Phạm vi dữ liệu.</param>
/// <param name="OfficerId">identity.officer.id.</param>
/// <param name="Active">Tài khoản đang hoạt động.</param>
/// <param name="RoleCodes">Vai trò.</param>
/// <param name="PermissionCodes">Mã quyền.</param>
/// <param name="AllowPersonalData">Có phạm vi cho phép dữ liệu cá nhân.</param>
/// <param name="SessionActive">Phiên còn hiệu lực (null khi không hỏi).</param>
public sealed record OfficerAccessLookup(
    DataScopeContext Scope,
    Guid OfficerId,
    bool Active,
    IReadOnlyList<string> RoleCodes,
    IReadOnlySet<string> PermissionCodes,
    bool AllowPersonalData,
    bool? SessionActive);

/// <summary>Tra ngữ cảnh truy cập cán bộ.</summary>
public interface IOfficerAccessProvider
{
    /// <summary>Theo sub của token (identity.officer.external_id); không có thì null.</summary>
    Task<OfficerAccessLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken);

    /// <summary>Họ tên cho nhãn nhật ký; lỗi thì null.</summary>
    Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken);
}

/// <summary>AccessService của identity-service.</summary>
public sealed class IdentityAccessProvider(AccessService.AccessServiceClient client, IOptions<GrpcEndpointsOptions> options)
    : IOfficerAccessProvider, IOfficerScopeDirectory
{
    /// <inheritdoc />
    public async Task<OfficerAccessLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(externalId);
        var request = new GetOfficerAccessContextByExternalIdRequest { ExternalId = externalId };
        if (sid is not null)
        {
            request.Sid = sid;
        }

        GetOfficerAccessContextByExternalIdResponse response;
        try
        {
            response = await client.GetOfficerAccessContextByExternalIdAsync(request, Call(cancellationToken)).ResponseAsync;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled || !cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không tra được quyền của cán bộ.", innerException: ex);
        }

        var context = response.AccessContext;
        if (context is null || !Guid.TryParse(context.OfficerId, out var officerId))
        {
            return null;
        }

        var active = context.AccountStatus == AccountStatus.Active;
        return new OfficerAccessLookup(
            DataScopeContext.FromAccessContext(context),
            officerId,
            active,
            active ? [.. context.Roles.Select(r => r.RoleCode).Order(StringComparer.Ordinal)] : [],
            active ? context.PermissionCodes.ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal),
            active && context.DataScopes.Any(s => s.AllowPersonalData),
            response.HasSessionActive ? response.SessionActive : null);
    }

    /// <inheritdoc />
    public async Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var request = new BatchGetOfficerNamesRequest();
        request.OfficerIds.Add(officerId.ToString("D"));
        try
        {
            var response = await client.BatchGetOfficerNamesAsync(request, Call(cancellationToken)).ResponseAsync;
            return response.Officers.FirstOrDefault(o => Guid.TryParse(o.OfficerId, out var id) && id == officerId)?.FullName is { Length: > 0 } name ? name : null;
        }
        catch (RpcException)
        {
            // Họ tên chỉ phục vụ nhãn hiển thị: identity-service tạm lỗi thì ghi tên vai trò, không chặn thao tác.
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<DataScopeContext> GetScopeAsync(Guid officerId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetOfficerAccessContextAsync(
                new GetOfficerAccessContextRequest { OfficerId = officerId.ToString("D") }, Call(cancellationToken)).ResponseAsync;
            return DataScopeContext.FromAccessContext(response);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return DataScopeContext.None;
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled || !cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không tra được phạm vi dữ liệu của cán bộ.", innerException: ex);
        }
    }

    private CallOptions Call(CancellationToken cancellationToken) =>
        new(deadline: DateTime.UtcNow.Add(options.Value.Timeout), cancellationToken: cancellationToken);
}

/// <summary>SettingService của transaction-service (system_setting).</summary>
public sealed class GrpcSystemSettings(SettingService.SettingServiceClient client, IOptions<GrpcEndpointsOptions> options) : ISystemSettings
{
    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> GetIntsAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var request = new GetSettingsRequest();
        request.Keys.AddRange(keys);
        GetSettingsResponse response;
        try
        {
            response = await client.GetSettingsAsync(request, new CallOptions(deadline: DateTime.UtcNow.Add(options.Value.Timeout), cancellationToken: cancellationToken)).ResponseAsync;
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled || !cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không đọc được cấu hình hệ thống.", innerException: ex);
        }

        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var setting in response.Settings)
        {
            if (TryParseInt(setting.ValueJson, out var value))
            {
                result[setting.Key] = value;
            }
        }

        return result;
    }

    /// <summary>value_json là số JSON (ví dụ <c>500</c>) hoặc chuỗi số (<c>"500"</c>).</summary>
    public static bool TryParseInt(string json, out int value)
    {
        value = 0;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return root.ValueKind switch
            {
                JsonValueKind.Number => root.TryGetInt32(out value),
                JsonValueKind.String => int.TryParse(root.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
                _ => false,
            };
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>Kiểm chữ ký số qua DocumentService.VerifySignature (docs/04 QT-SIG1–QT-SIG3).</summary>
public sealed class GrpcSignatureVerifier(Doc.DocumentService.DocumentServiceClient client, IOptions<GrpcEndpointsOptions> options) : ISignatureVerifier
{
    /// <inheritdoc />
    public async Task<SignatureCheck> VerifyAsync(SignatureBlock signature, Guid officerId, SignedAction action, CancellationToken cancellationToken)
    {
        var request = BuildRequest(signature, officerId, action);
        try
        {
            var response = await client.VerifySignatureAsync(request,
                new CallOptions(deadline: DateTime.UtcNow.Add(options.Value.Timeout), cancellationToken: cancellationToken));
            return new SignatureCheck(
                response.Valid,
                response.HasFailureReason ? response.FailureReason : null,
                response.SignedAt?.ToDateTimeOffset());
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("signature", "invalid_argument")], innerException: ex);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled || !cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không kiểm được chữ ký số.", innerException: ex);
        }
    }

    /// <summary>Dựng yêu cầu: đối tượng được ký là thân yêu cầu bỏ khối signature, chuẩn hoá JCS (QT-SIG1).</summary>
    public static Doc.VerifySignatureRequest BuildRequest(SignatureBlock signature, Guid officerId, SignedAction action)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(action);
        var body = new System.Text.Json.Nodes.JsonObject();
        foreach (var (name, value) in action.Body ?? [])
        {
            if (!string.Equals(name, SignedAction.SignatureProperty, StringComparison.Ordinal))
            {
                body[name] = value?.DeepClone();
            }
        }

        var signedObject = new Doc.SignedObject
        {
            ActionCode = action.ActionCode,
            TargetType = action.TargetType,
            TargetId = action.TargetId,
            BodyJson = Encoding.UTF8.GetString(JsonCanonicalizer.Canonicalize(body)),
        };
        if (action.TargetVersion is { } version)
        {
            signedObject.TargetVersion = version;
        }

        return new Doc.VerifySignatureRequest
        {
            SignatureId = signature.SignatureId,
            CertificateSerial = signature.CertificateSerial,
            OfficerId = officerId.ToString("D"),
            CitizenId = string.Empty,
            SignedDigest = ByteString.CopyFrom(action.Digest()),
            SignedObject = signedObject,
        };
    }
}
