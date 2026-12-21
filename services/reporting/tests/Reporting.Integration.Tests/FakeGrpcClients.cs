using Gddd.Document.V1;
using Gddd.Identity.V1;
using Gddd.Transaction.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace Gddd.Reporting.Integration.Tests;

internal static class Calls
{
    public static AsyncUnaryCall<T> Ok<T>(T response) =>
        new(Task.FromResult(response), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    public static AsyncUnaryCall<T> Fail<T>(StatusCode code) =>
        new(Task.FromException<T>(new RpcException(new Status(code, "giả lập"))), Task.FromResult(new Metadata()), () => new Status(code, "giả lập"), () => [], () => { });
}

/// <summary>Một cán bộ giả lập: vai trò, mã quyền, phạm vi (không phải cán bộ thật).</summary>
public sealed record FakeOfficer(Guid Id, string Role, bool CityWide, string[] Units, bool CanViewCaseContent, params string[] Permissions);

/// <summary>
/// AccessService giả lập của identity-service: sub = "kc-" + officer.id dạng N; sid bắt đầu "revoked-" là phiên đã thu hồi.
/// </summary>
public sealed class FakeAccessClient : AccessService.AccessServiceClient
{
    public Dictionary<Guid, FakeOfficer> Officers { get; } = [];

    public override AsyncUnaryCall<GetOfficerAccessContextByExternalIdResponse> GetOfficerAccessContextByExternalIdAsync(
        GetOfficerAccessContextByExternalIdRequest request, CallOptions options)
    {
        if (!request.ExternalId.StartsWith("kc-", StringComparison.Ordinal) || !Guid.TryParseExact(request.ExternalId[3..], "N", out var id)
            || Context(id) is not { } context)
        {
            return Calls.Fail<GetOfficerAccessContextByExternalIdResponse>(StatusCode.NotFound);
        }

        var response = new GetOfficerAccessContextByExternalIdResponse { AccessContext = context };
        if (request.HasSid)
        {
            response.SessionActive = !request.Sid.StartsWith("revoked-", StringComparison.Ordinal);
        }

        return Calls.Ok(response);
    }

    public override AsyncUnaryCall<GetOfficerAccessContextResponse> GetOfficerAccessContextAsync(GetOfficerAccessContextRequest request, CallOptions options) =>
        Guid.TryParse(request.OfficerId, out var id) && Context(id) is { } context
            ? Calls.Ok(context)
            : Calls.Fail<GetOfficerAccessContextResponse>(StatusCode.NotFound);

    public override AsyncUnaryCall<BatchGetOfficerNamesResponse> BatchGetOfficerNamesAsync(BatchGetOfficerNamesRequest request, CallOptions options)
    {
        var response = new BatchGetOfficerNamesResponse();
        foreach (var id in request.OfficerIds)
        {
            if (Guid.TryParse(id, out var g) && Officers.ContainsKey(g))
            {
                response.Officers.Add(new OfficerName { OfficerId = id, FullName = "Cán bộ giả lập", UnitName = "Đơn vị giả lập" });
            }
        }

        return Calls.Ok(response);
    }

    private GetOfficerAccessContextResponse? Context(Guid id)
    {
        if (!Officers.TryGetValue(id, out var officer))
        {
            return null;
        }

        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = id.ToString("D"),
            AccountStatus = officer.Role == "locked" ? AccountStatus.Locked : AccountStatus.Active,
            IsCityWide = officer.CityWide,
            CanViewCaseContent = officer.CanViewCaseContent,
        };
        if (response.AccountStatus != AccountStatus.Active)
        {
            return response;
        }

        response.Roles.Add(new OfficerRole { RoleCode = officer.Role });
        response.PermissionCodes.AddRange(officer.Permissions);
        response.EffectiveAdminUnitCodes.AddRange(officer.Units);
        return response;
    }
}

/// <summary>CaseExportService giả lập: trả số dòng cố định; tệp XLSX giả lập khi count_only = false.</summary>
public sealed class FakeCaseExportClient : CaseExportService.CaseExportServiceClient
{
    public int RowCount { get; set; } = 1;

    public byte[] File { get; set; } = "xlsx-gia-lap"u8.ToArray();

    public List<ExportCaseListRequest> Requests { get; } = [];

    public override AsyncUnaryCall<ExportCaseListResponse> ExportCaseListAsync(ExportCaseListRequest request, CallOptions options)
    {
        Requests.Add(request);
        if (request.Format != "xlsx")
        {
            return Calls.Fail<ExportCaseListResponse>(StatusCode.InvalidArgument);
        }

        return Calls.Ok(new ExportCaseListResponse
        {
            File = request.CountOnly ? ByteString.Empty : ByteString.CopyFrom(File),
            FileName = request.CountOnly ? string.Empty : "danh-sach-ho-so.xlsx",
            ContentType = request.CountOnly ? string.Empty : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            RowCount = RowCount,
        });
    }
}

/// <summary>SettingService giả lập: ngưỡng phê duyệt kết xuất và thời hạn các bước (giá trị giả lập).</summary>
public sealed class FakeSettingClient : SettingService.SettingServiceClient
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal)
    {
        ["export_approval_records"] = "1",
        ["sla_step3_verify_days"] = "3",
    };

    public override AsyncUnaryCall<GetSettingsResponse> GetSettingsAsync(GetSettingsRequest request, CallOptions options)
    {
        var response = new GetSettingsResponse();
        foreach (var key in request.Keys)
        {
            if (Values.TryGetValue(key, out var value))
            {
                response.Settings.Add(new Setting { Key = key, ValueJson = value, ValueType = "integer", Version = 1 });
            }
        }

        return Calls.Ok(response);
    }
}

/// <summary>DocumentService giả lập: chữ ký có signature_id bắt đầu "hop-le-" là hợp lệ.</summary>
public sealed class FakeDocumentClient : DocumentService.DocumentServiceClient
{
    public List<VerifySignatureRequest> Requests { get; } = [];

    public override AsyncUnaryCall<VerifySignatureResponse> VerifySignatureAsync(VerifySignatureRequest request, CallOptions options)
    {
        Requests.Add(request);
        var valid = request.SignatureId.StartsWith("hop-le-", StringComparison.Ordinal);
        var response = new VerifySignatureResponse { Valid = valid, SignedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow) };
        if (!valid)
        {
            response.FailureReason = "signature_mismatch";
        }

        return Calls.Ok(response);
    }
}
