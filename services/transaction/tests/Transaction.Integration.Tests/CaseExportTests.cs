using System.IO.Compression;
using System.Text;
using Gddd.Errors;
using Gddd.Transaction.V1;
using Grpc.Core;
using Grpc.Net.Client;
using Transaction.Integration.Tests;

namespace Transaction.Integration.Tests;

/// <summary>
/// CaseExportService.ExportCaseList: quyền case.list, phạm vi dữ liệu ở tầng truy vấn, bộ lọc GET /admin/cases,
/// count_only không sinh tệp và tệp XLSX có tên các bên cùng số định danh đã che.
/// </summary>
public sealed class CaseExportTests(ServiceFixture fixture)
{
    private CaseExportService.CaseExportServiceClient Client(out GrpcChannel channel)
    {
        channel = GrpcChannel.ForAddress(fixture.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fixture.Factory.Server.CreateHandler() });
        return new CaseExportService.CaseExportServiceClient(channel);
    }

    private static ExportCaseListRequest Request(Guid officer, string filtersJson, bool countOnly = false, string format = "xlsx", Guid? exportId = null) => new()
    {
        RequestingOfficerId = officer.ToString("D"),
        ExportRequestId = (exportId ?? Guid.CreateVersion7()).ToString("D"),
        Format = format,
        FiltersJson = filtersJson,
        CountOnly = countOnly,
    };

    private static string SheetXml(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task Counts_and_exports_case_in_officer_scope_with_parties_and_masked_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        var ta = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitTa);
        await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitNk);
        var caseCode = await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(ta.Id)));
        Assert.False(string.IsNullOrEmpty(caseCode));

        var client = Client(out var channel);
        using var _ = channel;
        var filters = $$"""{"case_code":"{{caseCode}}"}""";

        var count = await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerTa, filters, countOnly: true), cancellationToken: ct);
        Assert.Equal(1, count.RowCount);
        Assert.True(count.File.IsEmpty);

        var exported = await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerTa, filters), cancellationToken: ct);
        Assert.Equal(1, exported.RowCount);
        Assert.False(exported.File.IsEmpty);
        Assert.Equal("danh-sach-ho-so.xlsx", exported.FileName);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", exported.ContentType);
        var sheet = SheetXml(exported.File.ToByteArray());
        Assert.Contains(caseCode, sheet, StringComparison.Ordinal);
        Assert.Contains("Mã hồ sơ", sheet, StringComparison.Ordinal);
        Assert.Contains("Chuyển nhượng", sheet, StringComparison.Ordinal);
        Assert.Contains("Đã gửi, chờ tiếp nhận", sheet, StringComparison.Ordinal);
        Assert.Contains("0920•••••001", sheet, StringComparison.Ordinal);
        var partyName = await fixture.ScalarAsync<string>(
            "SELECT full_name FROM \"transaction\".case_party WHERE case_id = @id ORDER BY created_at LIMIT 1", ("id", Guid.Parse(ta.Id)));
        if (!string.IsNullOrEmpty(partyName))
        {
            Assert.Contains(partyName, sheet, StringComparison.Ordinal);
        }

        var unassigned = await client.ExportCaseListAsync(
            Request(FakeOfficerAccess.OfficerTa, $$"""{"case_code":"{{caseCode}}","officer_id":"unassigned","sort":"-submitted_at"}""", countOnly: true),
            cancellationToken: ct);
        Assert.Equal(1, unassigned.RowCount);

        // Cán bộ phường Ninh Kiều không thấy hồ sơ Tân An (phạm vi ở tầng truy vấn), kể cả khi hỏi đúng mã hồ sơ.
        var otherWard = await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerNk, filters, countOnly: true), cancellationToken: ct);
        Assert.Equal(0, otherWard.RowCount);
    }

    [Fact]
    public async Task Rejects_unpermitted_invalid_filters_and_format()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = Client(out var channel);
        using var _ = channel;

        var admin = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.ExportCaseListAsync(Request(FakeOfficerAccess.SystemAdmin, "{}", countOnly: true), cancellationToken: ct));
        Assert.Equal(StatusCode.PermissionDenied, admin.StatusCode);

        var unknown = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerTa, """{"citizen_id":"x"}""", countOnly: true), cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, unknown.StatusCode);
        Assert.Equal(ErrorCodes.ValidationUnknownFilter, GrpcErrors.FromRpcException(unknown).Code);

        var invalidValue = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerTa, """{"step_no":["9"]}""", countOnly: true), cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, invalidValue.StatusCode);

        var invalidOfficer = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerTa, """{"officer_id":"khong-phai-uuid"}""", countOnly: true), cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, invalidOfficer.StatusCode);

        var csv = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.ExportCaseListAsync(Request(FakeOfficerAccess.OfficerTa, "{}", countOnly: true, format: "csv"), cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, csv.StatusCode);

        var unknownOfficer = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.ExportCaseListAsync(Request(Guid.NewGuid(), "{}", countOnly: true), cancellationToken: ct));
        Assert.Equal(StatusCode.PermissionDenied, unknownOfficer.StatusCode);
    }
}
