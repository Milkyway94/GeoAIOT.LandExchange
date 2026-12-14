using System.Data.Common;
using System.Text.RegularExpressions;
using Gddd.Testing;
using Google.Protobuf;
using Any = Google.Protobuf.WellKnownTypes.Any;
using Google.Rpc;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using RpcStatus = Google.Rpc.Status;
using Status = Grpc.Core.Status;

namespace Gddd.Errors.Tests;

/// <summary>
/// Đọc bảng mục 3 và mục 4 của contracts/proto/LOI.md (quy ước lỗi gRPC, task T1.C3). libs/go
/// (<c>apperr/grpcmap_test.go</c>) đọc cùng tệp với cùng cách hiểu, nên hai thư viện không lệch nhau
/// được mà không đỏ.
/// </summary>
internal static partial class LoiTables
{
    private static readonly Lazy<(Dictionary<int, StatusCode> ByHttp, Dictionary<string, StatusCode> Exceptions,
        Dictionary<StatusCode, string> Reverse, string Fallback)> Loaded = new(Load);

    public static Dictionary<int, StatusCode> ByHttp => Loaded.Value.ByHttp;

    public static Dictionary<string, StatusCode> Exceptions => Loaded.Value.Exceptions;

    public static Dictionary<StatusCode, string> Reverse => Loaded.Value.Reverse;

    public static string Fallback => Loaded.Value.Fallback;

    [GeneratedRegex("`([A-Z0-9_]+)`")]
    private static partial Regex Tick();

    [GeneratedRegex(@"^\| (\d{3}) \| `([A-Z_]+)` \| (.*) \|$")]
    private static partial Regex Row3();

    [GeneratedRegex(@"^\| (.+?) \| `([A-Z0-9_]+)` \|$")]
    private static partial Regex Row4();

    [GeneratedRegex(@"^## (\d+)\. ")]
    private static partial Regex Title();

    public static StatusCode GrpcByName(string name) =>
        Enum.Parse<StatusCode>(name.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true);

    private static (Dictionary<int, StatusCode>, Dictionary<string, StatusCode>, Dictionary<StatusCode, string>, string) Load()
    {
        var byHttp = new Dictionary<int, StatusCode>();
        var exceptions = new Dictionary<string, StatusCode>(StringComparer.Ordinal);
        var reverse = new Dictionary<StatusCode, string>();
        var fallback = string.Empty;
        var section = 0;
        foreach (var line in File.ReadLines(Path.Combine(RepoPaths.Contracts, "proto", "LOI.md")))
        {
            var title = Title().Match(line);
            if (title.Success)
            {
                section = int.Parse(title.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                continue;
            }

            if (section == 3 && Row3().Match(line) is { Success: true } r3)
            {
                byHttp[int.Parse(r3.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)] = GrpcByName(r3.Groups[2].Value);
                foreach (var part in r3.Groups[3].Value.Split(';'))
                {
                    var arrow = part.IndexOf('→', StringComparison.Ordinal);
                    if (arrow < 0)
                    {
                        continue;
                    }

                    var target = GrpcByName(Tick().Match(part[arrow..]).Groups[1].Value);
                    foreach (Match code in Tick().Matches(part[..arrow]))
                    {
                        exceptions[code.Groups[1].Value] = target;
                    }
                }
            }
            else if (section == 4 && Row4().Match(line) is { Success: true } r4)
            {
                var grpc = Tick().Match(r4.Groups[1].Value);
                if (grpc.Success && !r4.Groups[1].Value.StartsWith("còn lại", StringComparison.Ordinal))
                {
                    reverse[GrpcByName(grpc.Groups[1].Value)] = r4.Groups[2].Value;
                }
                else
                {
                    fallback = r4.Groups[2].Value;
                }
            }
        }

        return (byHttp, exceptions, reverse, fallback);
    }
}

public sealed class GrpcErrorsTests
{
    [Fact]
    public void Grpc_status_of_every_code_matches_contracts_proto_LOI_section_3()
    {
        Assert.Equal(9, LoiTables.Exceptions.Count);
        Assert.All(LoiTables.Exceptions.Keys, c => Assert.True(ErrorCatalog.IsKnown(c), c));
        Assert.All(ErrorCatalog.All, d =>
        {
            if (!LoiTables.Exceptions.TryGetValue(d.Code, out var expected)
                && !LoiTables.ByHttp.TryGetValue(d.HttpStatus, out expected))
            {
                // Chỉ mã trong danh sách chờ hợp đồng được thiếu dòng; mã khác thiếu dòng là lỗi.
                Assert.True(PendingLoiRows.TryGetValue(d.Code, out var pending), $"{d.Code} (HTTP {d.HttpStatus}) không có dòng trong LOI.md mục 3");
                expected = pending;
            }

            Assert.True(expected == d.GrpcStatus, $"{d.Code}: Gddd.Errors {d.GrpcStatus}, LOI.md {expected}");
        });
    }

    /// <summary>
    /// CẦN CHỐT: LOI-410 — mã mà dòng HTTP của nó chưa có trong LOI.md mục 3 (DOCUMENT_DESTROYED, 410, task T4.C1).
    /// Giá trị tạm theo tiêu chí mục 3; khi contract-owner thêm dòng, phép thử dưới đỏ để xoá mục này.
    /// </summary>
    private static readonly Dictionary<string, StatusCode> PendingLoiRows = new(StringComparer.Ordinal)
    {
        [ErrorCodes.DocumentDestroyed] = StatusCode.FailedPrecondition,
    };

    [Fact]
    public void Pending_LOI_rows_are_still_missing_from_contracts_proto_LOI()
    {
        Assert.All(PendingLoiRows.Keys, c =>
        {
            Assert.True(ErrorCatalog.IsKnown(c), c);
            Assert.False(LoiTables.ByHttp.ContainsKey(ErrorCatalog.Get(c).HttpStatus), $"LOI.md đã có dòng cho {c}: xoá khỏi PendingLoiRows");
            Assert.False(LoiTables.Exceptions.ContainsKey(c), $"LOI.md đã có ngoại lệ cho {c}: xoá khỏi PendingLoiRows");
        });
    }

    [Fact]
    public void Status_without_error_info_maps_per_contracts_proto_LOI_section_4()
    {
        Assert.Equal(ErrorCodes.InternalError, LoiTables.Fallback);
        Assert.Equal(7, LoiTables.Reverse.Count);
        foreach (var status in Enum.GetValues<StatusCode>().Where(s => s != StatusCode.OK))
        {
            var expected = LoiTables.Reverse.TryGetValue(status, out var c) ? c : LoiTables.Fallback;
            var back = GrpcErrors.FromRpcException(new RpcException(new Status(status, "x")));
            Assert.True(expected == back.Code, $"{status}: được {back.Code}, LOI.md {expected}");
        }
    }

    [Fact]
    public void Round_trip_keeps_code_reason_and_field_details_in_standard_status_details()
    {
        var original = new GdddException(ErrorCodes.CasePartialAreaExceeded, reason: "partial area 120.50 exceeds parcel area 100.00",
            details: [new ErrorDetail("partial_area_m2", "exceeds")]);

        var rpc = GrpcErrors.ToRpcException(original);
        var back = GrpcErrors.FromRpcException(rpc);

        Assert.Equal(StatusCode.FailedPrecondition, rpc.StatusCode);
        Assert.Equal(ErrorCatalog.Get(ErrorCodes.CasePartialAreaExceeded).DefaultMessage, rpc.Status.Detail);
        Assert.Equal(ErrorCodes.CasePartialAreaExceeded, back.Code);
        Assert.Equal(original.Reason, back.Reason);
        Assert.Equal([new ErrorDetail("partial_area_m2", "exceeds")], back.Details!);
        Assert.Equal(["grpc-status-details-bin"], rpc.Trailers.Select(t => t.Key));
    }

    [Fact]
    public void Wire_format_is_google_rpc_status_with_error_info_and_bad_request_like_libs_go()
    {
        var rpc = GrpcErrors.ToRpcException(new GdddException(ErrorCodes.ValidationFailed,
            details: [new ErrorDetail("state", "current_state_not_allowed")]));

        var status = RpcStatus.Parser.ParseFrom(rpc.Trailers.GetValueBytes(GrpcErrors.StatusDetailsKey));
        var info = status.Details[0].Unpack<ErrorInfo>();
        var badRequest = status.Details[1].Unpack<BadRequest>();

        Assert.Equal((int)StatusCode.InvalidArgument, status.Code);
        Assert.Equal("type.googleapis.com/google.rpc.ErrorInfo", status.Details[0].TypeUrl);
        Assert.Equal(("VALIDATION_FAILED", "gddd-cantho"), (info.Reason, info.Domain));
        Assert.Empty(info.Metadata);
        Assert.Equal(("state", "current_state_not_allowed"), (badRequest.FieldViolations[0].Field, badRequest.FieldViolations[0].Description));
    }

    [Fact]
    public void Error_from_go_service_is_read_with_db_reason()
    {
        // Dựng như apperr.(*Error).GRPCStatus bên Go: ErrorInfo với metadata db_reason.
        var info = new ErrorInfo { Reason = ErrorCodes.CaseTypeIncompatible, Domain = "gddd-cantho" };
        info.Metadata.Add("db_reason", "chk_case_type_compatibility: open transfer blocks mortgage");
        var rpc = RpcFrom(StatusCode.FailedPrecondition, info);

        var back = GrpcErrors.FromRpcException(rpc);

        Assert.Equal(ErrorCodes.CaseTypeIncompatible, back.Code);
        Assert.Equal("chk_case_type_compatibility: open transfer blocks mortgage", back.Reason);
    }

    [Fact]
    public void Db_constraint_code_without_db_reason_or_foreign_domain_is_not_trusted()
    {
        var noReason = RpcFrom(StatusCode.FailedPrecondition, new ErrorInfo { Reason = ErrorCodes.CaseTypeIncompatible, Domain = "gddd-cantho" });
        var foreign = RpcFrom(StatusCode.NotFound, new ErrorInfo { Reason = ErrorCodes.DataScopeDenied, Domain = "khac.example" });
        var unknown = RpcFrom(StatusCode.FailedPrecondition, new ErrorInfo { Reason = "MADE_UP", Domain = "gddd-cantho" });

        Assert.Equal(ErrorCodes.InternalError, GrpcErrors.FromRpcException(noReason).Code);
        Assert.Equal(ErrorCodes.NotFound, GrpcErrors.FromRpcException(foreign).Code);
        Assert.Equal(ErrorCodes.InternalError, GrpcErrors.FromRpcException(unknown).Code);
    }

    private static RpcException RpcFrom(StatusCode code, ErrorInfo info)
    {
        var status = new RpcStatus { Code = (int)code, Message = "x" };
        status.Details.Add(Any.Pack(info));
        return new RpcException(new Status(code, "x"), new Metadata { { GrpcErrors.StatusDetailsKey, status.ToByteArray() } });
    }
}

/// <summary>Lỗi giả có SQLSTATE, thay cho PostgresException để không phụ thuộc Npgsql.</summary>
internal sealed class FakeDbException(string sqlState, string message) : DbException(message)
{
    public override string SqlState => sqlState;
}

public sealed class DatabaseErrorsTests
{
    [Theory]
    [InlineData("42501: new row violates row-level security policy for table \"transaction_case\"", ErrorCodes.DataScopeDenied)]
    [InlineData("42501: permission denied for table saved_listing", ErrorCodes.PermissionDenied)]
    [InlineData("42501: permission denied to set role \"gddd_public_read\"", ErrorCodes.PermissionDenied)]
    public void Sqlstate_42501_maps_to_data_scope_or_permission(string message, string expected)
    {
        var wrapped = new InvalidOperationException("ef", new FakeDbException("42501", message));

        Assert.True(DatabaseErrors.TryTranslate(wrapped, out var error));
        Assert.Equal(expected, error.Code);
        Assert.Equal(403, error.Definition.HttpStatus);
    }

    [Fact]
    public void Other_sqlstate_is_not_translated()
    {
        Assert.False(DatabaseErrors.TryTranslate(new FakeDbException("23505", "duplicate key"), out _));
    }

    [Fact]
    public async Task Handler_returns_403_data_scope_denied_for_unhandled_rls_error()
    {
        var handler = new GdddExceptionHandler(NullLogger<GdddExceptionHandler>.Instance, TimeProvider.System);
        var context = new DefaultHttpContext { TraceIdentifier = "req-rls" };
        context.Response.Body = new MemoryStream();

        await handler.TryHandleAsync(context,
            new FakeDbException("42501", "new row violates row-level security policy for table \"transaction_case\""),
            TestContext.Current.CancellationToken);

        Assert.Equal(403, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("DATA_SCOPE_DENIED", body, StringComparison.Ordinal);
        Assert.DoesNotContain("transaction_case", body, StringComparison.Ordinal);
    }
}
