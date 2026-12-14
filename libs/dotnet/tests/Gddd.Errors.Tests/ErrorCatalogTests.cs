using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gddd.Testing;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gddd.Errors.Tests;

public sealed partial class ErrorCatalogTests
{
    // Một dòng mã lỗi của docs/04 mục 1.5: cột HTTP và cột cuối "Câu hiển thị".
    private sealed record DocRowData(int HttpStatus, string Message);

    // Đọc bảng mã lỗi ở docs/04-api.md mục 1.5 và so với ErrorCatalog: thiếu, thừa, sai HTTP hay sai câu đều thất bại.
    // Dòng có dạng | `MÃ` | HTTP | Nghĩa | Việc client | Câu hiển thị |; câu không chứa ký tự |.
    private static Dictionary<string, DocRowData> ReadDocTable()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoPaths.Docs, "04-api.md"));
        var start = Array.FindIndex(lines, l => l.StartsWith("### 1.5 ", StringComparison.Ordinal));
        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("### ", StringComparison.Ordinal));
        var table = new Dictionary<string, DocRowData>(StringComparer.Ordinal);
        for (var i = start; i < end; i++)
        {
            var match = DocRow().Match(lines[i]);
            if (match.Success)
            {
                var cells = lines[i].Trim().Trim('|').Split('|');
                table[match.Groups[1].Value] = new DocRowData(
                    int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
                    cells[^1].Trim());
            }
        }

        return table;
    }

    [GeneratedRegex(@"^\| `([A-Z0-9_]+)` \| (\d{3}) \|")]
    private static partial Regex DocRow();

    [Fact]
    public void Catalog_matches_docs_04_section_1_5_exactly()
    {
        var doc = ReadDocTable();

        Assert.Equal(55, doc.Count);
        Assert.Equal(doc.Keys.Order(), ErrorCatalog.All.Select(d => d.Code).Order());
        foreach (var definition in ErrorCatalog.All)
        {
            Assert.Equal(doc[definition.Code].HttpStatus, definition.HttpStatus);
        }
    }

    [Fact]
    public void Default_messages_match_docs_04_section_1_5_display_column()
    {
        var doc = ReadDocTable();

        Assert.Equal(55, doc.Count);
        var mismatches = ErrorCatalog.All
            .Where(d => !string.Equals(doc[d.Code].Message, d.DefaultMessage, StringComparison.Ordinal))
            .Select(d => $"{d.Code}: \"{d.DefaultMessage}\" != docs/04 \"{doc[d.Code].Message}\"")
            .ToArray();
        Assert.True(mismatches.Length == 0, string.Join(Environment.NewLine, mismatches));
        Assert.All(doc.Values, r => Assert.False(string.IsNullOrWhiteSpace(r.Message)));
    }

    [Fact]
    public void ErrorCodes_constants_are_all_in_catalog()
    {
        var constants = typeof(ErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetValue(null)!)
            .ToArray();

        Assert.Equal(ErrorCatalog.All.Count, constants.Length);
        Assert.All(constants, c => Assert.True(ErrorCatalog.IsKnown(c), c));
    }

    [Fact]
    public void Removed_password_login_codes_are_not_present()
    {
        Assert.False(ErrorCatalog.IsKnown("AUTH_MFA_REQUIRED"));
        Assert.False(ErrorCatalog.IsKnown("AUTH_INVALID_CREDENTIALS"));
    }

    [Fact]
    public void Nine_database_constraint_codes_are_flagged()
    {
        Assert.Equal(9, ErrorCatalog.DatabaseConstraintCodes.Count);
        Assert.Equal(
            ErrorCatalog.DatabaseConstraintCodes.Order(),
            ErrorCatalog.All.Where(d => d.IsDatabaseConstraint).Select(d => d.Code).Order());
    }

    [Fact]
    public void Database_constraint_code_without_reason_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new GdddException(ErrorCodes.CaseTypeIncompatible));
        var ok = new GdddException(ErrorCodes.CaseTypeIncompatible, reason: "Thua dat dang co ho so CT-NK-025-148");
        Assert.Equal("Thua dat dang co ho so CT-NK-025-148", ok.Reason);
    }

    [Fact]
    public void Code_with_inner_exception_keeps_the_code_not_internal_error()
    {
        // Lời gọi phổ biến ở service: hai đối số (mã, innerException:) trúng hàm dựng (string, Exception).
        var inner = new InvalidOperationException("goc");
        var error = new GdddException(ErrorCodes.ConflictDuplicate, innerException: inner);

        Assert.Equal(ErrorCodes.ConflictDuplicate, error.Code);
        Assert.Equal(ErrorCatalog.Get(ErrorCodes.ConflictDuplicate).DefaultMessage, error.Message);
        Assert.Same(inner, error.InnerException);
        Assert.Throws<ArgumentException>(() => new GdddException(ErrorCodes.CaseTypeIncompatible, inner));
    }

    [Fact]
    public void Unknown_code_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new GdddException("SOMETHING_NEW"));
    }

    [Theory]
    [InlineData(ErrorCodes.ValidationFailed, StatusCode.InvalidArgument)]
    [InlineData(ErrorCodes.AuthRequired, StatusCode.Unauthenticated)]
    [InlineData(ErrorCodes.DataScopeDenied, StatusCode.PermissionDenied)]
    [InlineData(ErrorCodes.NotFound, StatusCode.NotFound)]
    [InlineData(ErrorCodes.ConflictStaleVersion, StatusCode.Aborted)]
    [InlineData(ErrorCodes.CaseInvalidTransition, StatusCode.FailedPrecondition)]
    [InlineData(ErrorCodes.RateLimited, StatusCode.ResourceExhausted)]
    [InlineData(ErrorCodes.IntegrationUnavailable, StatusCode.Unavailable)]
    [InlineData(ErrorCodes.IntegrationNotConnected, StatusCode.FailedPrecondition)]
    [InlineData(ErrorCodes.ConflictDuplicate, StatusCode.AlreadyExists)]
    [InlineData(ErrorCodes.ConsentRequired, StatusCode.FailedPrecondition)]
    [InlineData(ErrorCodes.SignerCertificateNotRegistered, StatusCode.FailedPrecondition)]
    [InlineData(ErrorCodes.InternalError, StatusCode.Internal)]
    public void Grpc_status_per_code_matches_shared_table_samples(string code, StatusCode expected)
    {
        Assert.Equal(expected, ErrorCatalog.Get(code).GrpcStatus);
    }

    [Fact]
    public void Signer_certificate_not_registered_is_422_failed_precondition_with_provider_ref_detail()
    {
        // docs/04 mục 1.5 và 3.6a QT-SB3 (T2.C11): 422, gRPC FAILED_PRECONDITION theo dòng 422 mặc định của LOI.md;
        // details trỏ provider_signer_ref, mã lý do như failure_reason của VerifySignature.
        var definition = ErrorCatalog.Get(ErrorCodes.SignerCertificateNotRegistered);
        Assert.Equal(422, definition.HttpStatus);
        Assert.Equal(StatusCode.FailedPrecondition, definition.GrpcStatus);

        var original = new GdddException(ErrorCodes.SignerCertificateNotRegistered,
            details: [new ErrorDetail("provider_signer_ref", "certificate_revoked")]);
        var back = GrpcErrors.FromRpcException(GrpcErrors.ToRpcException(original));
        Assert.Equal(ErrorCodes.SignerCertificateNotRegistered, back.Code);
        Assert.Equal("provider_signer_ref", Assert.Single(back.Details!).Field);
    }

    [Fact]
    public void Privacy_request_invalid_transition_is_422_failed_precondition_with_issue_detail()
    {
        // docs/04 mục 1.5 và QT-PR12, QT-PR14 (T4.C1): lý do cụ thể ở details[].issue, không ở reason.
        var definition = ErrorCatalog.Get(ErrorCodes.PrivacyRequestInvalidTransition);
        Assert.Equal(422, definition.HttpStatus);
        Assert.Equal(StatusCode.FailedPrecondition, definition.GrpcStatus);

        var original = new GdddException(ErrorCodes.PrivacyRequestInvalidTransition,
            details: [new ErrorDetail("request_type", "refuse_only_deletion")]);
        var back = GrpcErrors.FromRpcException(GrpcErrors.ToRpcException(original));
        Assert.Equal(ErrorCodes.PrivacyRequestInvalidTransition, back.Code);
        Assert.Equal("refuse_only_deletion", Assert.Single(back.Details!).Issue);
    }

    [Fact]
    public void Document_destroyed_is_410_and_round_trips_through_grpc()
    {
        // docs/04 mục 1.5 và QT-RT11 (T4.C1). Mã gRPC tạm: CẦN CHỐT LOI-410 (LOI.md mục 3 chưa có dòng 410).
        var definition = ErrorCatalog.Get(ErrorCodes.DocumentDestroyed);
        Assert.Equal(410, definition.HttpStatus);
        Assert.Equal(StatusCode.FailedPrecondition, definition.GrpcStatus);

        var back = GrpcErrors.FromRpcException(GrpcErrors.ToRpcException(new GdddException(ErrorCodes.DocumentDestroyed)));
        Assert.Equal(ErrorCodes.DocumentDestroyed, back.Code);
        Assert.Equal(410, ErrorCatalog.Get(back.Code).HttpStatus);
    }

    [Fact]
    public void Messages_are_vietnamese_without_table_names()
    {
        Assert.All(ErrorCatalog.All, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.DefaultMessage));
            Assert.DoesNotMatch("[a-z]+_[a-z]+", d.DefaultMessage);
        });
    }
}

public sealed class ErrorResponseTests
{
    [Fact]
    public void Response_serializes_to_docs_04_section_1_4_shape()
    {
        var at = new DateTimeOffset(2026, 12, 8, 7, 32, 8, TimeSpan.Zero);
        var details = new[] { new ErrorDetail("state", "current_state_not_allowed", JsonSerializer.SerializeToElement("suspended")) };
        var response = ErrorResponses.Create(ErrorCodes.CaseInvalidTransition, "01JF8K2M4QX7V9ZB3N6T5R8W1A", at, details: details);

        var json = JsonSerializer.Serialize(response, ErrorJsonContext.Default.ErrorResponse);
        using var doc = JsonDocument.Parse(json);
        var error = doc.RootElement.GetProperty("error");

        Assert.Equal("CASE_INVALID_TRANSITION", error.GetProperty("code").GetString());
        Assert.Equal("01JF8K2M4QX7V9ZB3N6T5R8W1A", error.GetProperty("request_id").GetString());
        Assert.Equal("2026-12-08T14:32:08+07:00", error.GetProperty("occurred_at").GetString());
        Assert.Equal("/api/v1/errors/CASE_INVALID_TRANSITION", error.GetProperty("doc_url").GetString());
        Assert.Equal("suspended", error.GetProperty("details")[0].GetProperty("value").GetString());
        Assert.False(error.TryGetProperty("reason", out _));
    }

    [Fact]
    public async Task Exception_handler_writes_status_and_envelope()
    {
        var handler = new GdddExceptionHandler(NullLogger<GdddExceptionHandler>.Instance, TimeProvider.System);
        var context = new DefaultHttpContext { TraceIdentifier = "req-1" };
        context.Response.Body = new MemoryStream();

        var handled = await handler.TryHandleAsync(context, new GdddException(ErrorCodes.NotFound), TestContext.Current.CancellationToken);

        Assert.True(handled);
        Assert.Equal(404, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("NOT_FOUND", doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("req-1", doc.RootElement.GetProperty("error").GetProperty("request_id").GetString());
    }

    [Fact]
    public async Task Unknown_exception_becomes_internal_error_without_technical_detail()
    {
        var handler = new GdddExceptionHandler(NullLogger<GdddExceptionHandler>.Instance, TimeProvider.System);
        var context = new DefaultHttpContext { TraceIdentifier = "req-2" };
        context.Response.Body = new MemoryStream();

        await handler.TryHandleAsync(context, new InvalidOperationException("relation \"transaction_case\" does not exist"), TestContext.Current.CancellationToken);

        Assert.Equal(500, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("INTERNAL_ERROR", body, StringComparison.Ordinal);
        Assert.DoesNotContain("transaction_case", body, StringComparison.Ordinal);
    }
}
