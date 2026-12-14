using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using System.Text;
using System.Text.Json.Nodes;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// T2.6h theo hợp đồng T2.C13: PATCH verification bắt buộc If-Match là version của hồ sơ, trả ETag mới (docs/04
/// QT-VD1); /receive nhận Idempotency-Key tuỳ chọn và phát lại phản hồi lần đầu (QT-RC1). Dữ liệu giả lập.
/// </summary>
public sealed class T26hTests(ServiceFixture fixture)
{
    private const string NoDispute = "no_dispute";

    private static JsonObject DecideBody(string result = "pass") =>
        new() { ["result"] = result, ["data_source"] = "court", ["source_reference"] = "Tra cứu giả lập" };

    private async Task<string> VerifyingAsync()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        var claimed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(claimed.Status == 200, claimed.Body);
        return id;
    }

    private Task<long> OfficialCountAsync(string id) => fixture.ScalarAsync<long>(
        "SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND condition_code = 'no_dispute' AND NOT is_preliminary",
        ("id", Guid.Parse(id)));

    private Task<int> DbVersionAsync(string id) =>
        fixture.ScalarAsync<int>("SELECT version FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)));

    private static async Task<ApiResponse> SendRawAsync(HttpClient client, HttpMethod method, string url, JsonObject body, string? ifMatch, string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(method, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new ApiResponse((int)response.StatusCode, text, response.Headers.ETag?.Tag);
    }

    [Fact]
    public async Task GetCase_And_GetVerification_ReturnETag_EqualToCaseVersion()
    {
        var id = await VerifyingAsync();
        var officer = fixture.Officer(OfficerTa);

        var detail = await Api.GetAsync(officer, "/api/v1/admin/cases/" + id);
        var verification = await Api.GetAsync(officer, $"/api/v1/admin/cases/{id}/verification");

        Assert.True(detail.Status == 200, detail.Body);
        Assert.True(verification.Status == 200, verification.Body);
        var version = await DbVersionAsync(id);
        Assert.Equal(version, detail.Version);
        Assert.Equal(version, detail.Data["version"]!.GetValue<int>());
        Assert.Equal(version, verification.Version);
    }

    [Fact]
    public async Task Decide_WithoutIfMatch_Is400Required_AndWritesNothing()
    {
        var id = await VerifyingAsync();
        var officer = fixture.Officer(OfficerTa);
        var before = await OfficialCountAsync(id);
        var version = await DbVersionAsync(id);

        var r = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/{NoDispute}", DecideBody());

        Assert.Equal(400, r.Status);
        OpenApiContract.AssertError(r.Body, "VALIDATION_FAILED");
        var detail = r.Json["error"]!["details"]!.AsArray().Single()!;
        Assert.Equal(("If-Match", "required"), (detail["field"]!.GetValue<string>(), detail["issue"]!.GetValue<string>()));
        Assert.Equal(before, await OfficialCountAsync(id));
        Assert.Equal(version, await DbVersionAsync(id));
    }

    [Fact]
    public async Task Decide_WithMalformedIfMatch_Is400InvalidFormat()
    {
        var id = await VerifyingAsync();

        var r = await SendRawAsync(fixture.Officer(OfficerTa), HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/{NoDispute}", DecideBody(), "\"abc\"", null);

        Assert.Equal(400, r.Status);
        OpenApiContract.AssertError(r.Body, "VALIDATION_FAILED");
        Assert.Equal("invalid_format", r.Json["error"]!["details"]![0]!["issue"]!.GetValue<string>());
    }

    [Fact]
    public async Task Decide_WithStaleIfMatch_Is409_AndWritesNothing()
    {
        var id = await VerifyingAsync();
        var officer = fixture.Officer(OfficerTa);
        var before = await OfficialCountAsync(id);
        var version = await DbVersionAsync(id);

        var r = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/{NoDispute}", DecideBody(), ifMatch: version - 1);

        Assert.Equal(409, r.Status);
        OpenApiContract.AssertError(r.Body, "CONFLICT_STALE_VERSION");
        Assert.Equal(before, await OfficialCountAsync(id));
        Assert.Equal(version, await DbVersionAsync(id));
    }

    [Fact]
    public async Task Decide_WithCurrentIfMatch_IncrementsCaseVersion_ReturnsNewETag_AndOldETagThenConflicts()
    {
        var id = await VerifyingAsync();
        var officer = fixture.Officer(OfficerTa);
        var version = await CaseFlowTests.OfficerVersionAsync(officer, id);

        var first = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/{NoDispute}", DecideBody("manual_check"), ifMatch: version);

        Assert.True(first.Status == 200, first.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/verification/{condition_code}", "patch", 200, first.Body);
        Assert.Equal(version + 1, first.Version);
        Assert.Equal(version + 1, await DbVersionAsync(id));
        Assert.Equal(version + 1, await CaseFlowTests.OfficerVersionAsync(officer, id));

        // Cán bộ thứ hai dựng trên màn hình cũ: 409, không ghi đè lặng lẽ.
        var stale = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/{NoDispute}", DecideBody(), ifMatch: version);
        Assert.Equal(409, stale.Status);
        OpenApiContract.AssertError(stale.Body, "CONFLICT_STALE_VERSION");

        // Dùng ETag vừa nhận thì ghi được.
        var second = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/{NoDispute}", DecideBody(), ifMatch: first.Version);
        Assert.True(second.Status == 200, second.Body);
        Assert.Equal(version + 2, second.Version);
        Assert.Equal(2L, await OfficialCountAsync(id));
        Assert.Equal("pass", await fixture.ScalarAsync<string>(
            "SELECT result::text FROM transaction.verification_check WHERE case_id = @id AND condition_code = 'no_dispute' AND NOT is_preliminary AND superseded_at IS NULL",
            ("id", Guid.Parse(id))));
    }

    [Fact]
    public async Task Decide_FifthCheckCode_IsNotAPathValue()
    {
        // QT-V55-6: kiểm bổ sung thứ năm không có endpoint ghi riêng.
        var id = await VerifyingAsync();
        var officer = fixture.Officer(OfficerTa);

        var r = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/no_right_restriction", DecideBody(),
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));

        Assert.Equal(400, r.Status);
        OpenApiContract.AssertError(r.Body, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Receive_WithIdempotencyKey_ReplaysFirstResponse_AndWritesOnce()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var version = await CaseFlowTests.OfficerVersionAsync(officer, id);
        var key = Guid.NewGuid().ToString("N");
        var url = $"/api/v1/admin/cases/{id}/receive";
        var body = new JsonObject { ["note"] = "Tiếp nhận giả lập" };

        var first = await SendWithReplayAsync(officer, url, body, version, key);
        var again = await SendWithReplayAsync(officer, url, body, version, key);

        Assert.True(first.Response.Status == 200, first.Response.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/receive", "post", 200, first.Response.Body);
        Assert.Null(first.Replay);
        Assert.True(again.Response.Status == 200, again.Response.Body);
        Assert.Equal("true", again.Replay);
        Assert.Equal(first.Response.Json["data"]!.ToJsonString(), again.Response.Json["data"]!.ToJsonString());
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND to_state = 'received'", ("id", Guid.Parse(id))));

        // Cùng khoá, thân khác: IDEMPOTENCY_KEY_REUSED.
        var reused = await SendWithReplayAsync(officer, url, new JsonObject { ["note"] = "Thân khác giả lập" }, version, key);
        Assert.Equal(409, reused.Response.Status);
        OpenApiContract.AssertError(reused.Response.Body, "IDEMPOTENCY_KEY_REUSED");
    }

    [Fact]
    public async Task Receive_WithoutIdempotencyKey_WorksAsBefore_RepeatIsStale()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var version = await CaseFlowTests.OfficerVersionAsync(officer, id);
        var url = $"/api/v1/admin/cases/{id}/receive";

        var first = await SendWithReplayAsync(officer, url, new JsonObject(), version, null);
        var again = await SendWithReplayAsync(officer, url, new JsonObject(), version, null);

        Assert.True(first.Response.Status == 200, first.Response.Body);
        Assert.Equal(409, again.Response.Status);
        OpenApiContract.AssertError(again.Response.Body, "CONFLICT_STALE_VERSION");
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND to_state = 'received'", ("id", Guid.Parse(id))));
    }

    private static async Task<(ApiResponse Response, string? Replay)> SendWithReplayAsync(HttpClient client, string url, JsonObject body, int version, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var replay = response.Headers.TryGetValues("Idempotent-Replay", out var values) ? string.Join(",", values) : null;
        return (new ApiResponse((int)response.StatusCode, text, response.Headers.ETag?.Tag), replay);
    }
}

/// <summary>Đọc header của T2.6h ở mức đơn vị (không cần CSDL): If-Match (QT-VD1), Idempotency-Key tuỳ chọn (QT-RC1).</summary>
public sealed class T26hHeaderUnitTests
{
    private static DefaultHttpContext With(string name, string? value)
    {
        var http = new DefaultHttpContext();
        if (value is not null)
        {
            http.Request.Headers[name] = value;
        }

        return http;
    }

    [Theory]
    [InlineData("\"7\"", 7)]
    [InlineData("W/\"7\"", 7)]
    [InlineData("7", 7)]
    public void IfMatch_ParsesVersion(string header, int expected) =>
        Assert.Equal(expected, Transaction.Api.Endpoints.Http.IfMatch(With("If-Match", header)));

    [Theory]
    [InlineData(null, "required")]
    [InlineData("", "required")]
    [InlineData("   ", "required")]
    [InlineData("\"abc\"", "invalid_format")]
    [InlineData("\"-1\"", "invalid_format")]
    [InlineData("*", "invalid_format")]
    public void IfMatch_MissingOrMalformed_IsValidationFailed(string? header, string issue)
    {
        var ex = Assert.Throws<Gddd.Errors.GdddException>(() => Transaction.Api.Endpoints.Http.IfMatch(With("If-Match", header)));
        Assert.Equal(Gddd.Errors.ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(new Gddd.Errors.ErrorDetail("If-Match", issue), Assert.Single(ex.Details!));
    }

    [Fact]
    public void OptionalKey_AbsentIsNull_PresentIsReturned_TooLongIs400()
    {
        Assert.Null(Transaction.Api.Endpoints.IdempotencyGuard.OptionalKey(With("Idempotency-Key", null)));
        Assert.Equal("khoa-1", Transaction.Api.Endpoints.IdempotencyGuard.OptionalKey(With("Idempotency-Key", "khoa-1")));
        var ex = Assert.Throws<Gddd.Errors.GdddException>(() => Transaction.Api.Endpoints.IdempotencyGuard.OptionalKey(With("Idempotency-Key", new string('k', 65))));
        Assert.Equal(Gddd.Errors.ErrorCodes.ValidationFailed, ex.Code);
    }
}
