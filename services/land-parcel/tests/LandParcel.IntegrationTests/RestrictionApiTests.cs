using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Landparcel.V1;
using Grpc.Net.Client;
using LandParcel.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>
/// M-06 ngăn chặn và hạn chế quyền qua REST: ghi nhận, gỡ, xác nhận mục chờ rà, rà hiệu lực; phạm vi phường
/// xã ở tầng truy vấn; kiểm toán, ghi mốc và sự kiện qua outbox; đối chiếu OpenAPI và schema sự kiện.
/// </summary>
public sealed class RestrictionApiTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(HttpStatusCode Status, string Body, JsonElement Root, HttpResponseHeaders Headers)> SendAsync(
        HttpClient client, HttpMethod method, string url, HttpContent? content = null, string? ifMatch = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative)) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        using var response = await client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        return (response.StatusCode, body, doc.RootElement.Clone(), response.Headers);
    }

    private static StringContent Json(JsonObject body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static MultipartFormDataContent CreateForm(string parcelCode, string documentNo, string issuingAuthority = "Toà án nhân dân Giả Lập")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(parcelCode), "parcel_code" },
            { new StringContent(documentNo), "document_no" },
            { new StringContent("court_order"), "restriction_type" },
            { new StringContent(issuingAuthority), "issuing_authority" },
            { new StringContent("2026-12-01"), "issued_date" },
            { new StringContent("2026-12-01"), "effective_from" },
            { new StringContent("block_all"), "impact" },
            { new StringContent("no_dispute"), "affects_condition" },
            { new StringContent("court_manual"), "source" },
        };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF-1.4 ban scan gia lap"));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "scanned_file", "quyet-dinh-gia-lap.pdf");
        return form;
    }

    private static JsonObject ReleaseBody(string note = "Đã có quyết định huỷ bỏ biện pháp ngăn chặn (giả lập).") => new()
    {
        ["release_note"] = note,
        ["signature"] = new JsonObject
        {
            ["signature_id"] = "SIG-GIA-LAP-1",
            ["certificate_serial"] = "CERT-GIA-LAP-1",
            ["signed_at"] = "2026-12-13T02:00:00Z",
        },
    };

    private Task<string?> TradeStatusAsync(Guid parcelId) =>
        fx.ScalarAsync<string>("SELECT trade_status::text FROM shared.land_parcel WHERE id = @id", ("id", parcelId));

    private Task<string?> AuditAsync(string actionCode, Guid restrictionId) =>
        fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = @a AND payload->>'target_id' = @t",
            ("a", actionCode), ("t", restrictionId.ToString("D")));

    private Task<byte[]> EventAsync(string topic, string eventName, string key, string value) =>
        KafkaEvents.FindAsync(fx.KafkaBootstrap, topic,
            n => n["event_name"]?.GetValue<string>() == eventName && n["payload"]?[key]?.GetValue<string>() == value,
            TimeSpan.FromSeconds(60));

    [Fact]
    public async Task Create_restricts_parcel_in_one_transaction_with_audit_anchor_and_event_then_release_restores()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var key = "kiem-thu-" + Guid.NewGuid().ToString("N");
        var (status, body, root, _) = await SendAsync(officer, HttpMethod.Post, "/api/v1/admin/restrictions", CreateForm("GL-TA-031", "QĐ 31/GL"), idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, status);
        OpenApiContract.AssertResponse("/admin/restrictions", "post", 201, body);
        var data = root.GetProperty("data");
        var id = Guid.Parse(data.GetProperty("id").GetString()!);
        Assert.Equal("active", data.GetProperty("status").GetString());
        Assert.Equal("restricted", data.GetProperty("side_effects").GetProperty("parcel_trade_status_set_to").GetString());
        Assert.Equal("restricted", await TradeStatusAsync(Seed.ParcelRestrictCreate));
        Assert.Contains(fx.Scans.Stored.Keys, k => k.StartsWith($"restriction-scans/{Seed.ParcelRestrictCreate:D}/{id:D}/", StringComparison.Ordinal));

        // Kiểm toán kèm ghi mốc restriction_add, ghi mốc ngay (QT-R5).
        var audit = JsonNode.Parse((await AuditAsync("restriction.create", id))!)!;
        Assert.Equal("immediate", audit["anchor_mode"]!.GetValue<string>());
        Assert.Equal("restriction_add", audit["ledger_record"]!["record_type"]!.GetValue<string>());
        // docs/09 mục 9.6: record_id là id bản ghi quyết định, không phải id văn bản bị tác động.
        var createRecordId = audit["ledger_record"]!["record_id"]!.GetValue<string>();
        Assert.NotEqual(id.ToString("D"), createRecordId);

        // restriction.created qua relay outbox, đúng schema, affected_case_ids rỗng (hợp đồng T2.C1).
        var created = await EventAsync("gddd.domain.restriction", "restriction.created", "restriction_id", id.ToString("D"));
        EventSchemas.AssertValid(created);
        Assert.Empty(JsonNode.Parse(created)!["payload"]!["affected_case_ids"]!.AsArray());
        EventSchemas.AssertValid(await EventAsync("gddd.domain.audit", "audit.entry_recorded", "target_id", id.ToString("D")));

        // Gửi lại cùng khoá: trả lại văn bản đã ghi, không ghi lần hai.
        var (replay, replayBody, _, replayHeaders) = await SendAsync(officer, HttpMethod.Post, "/api/v1/admin/restrictions", CreateForm("GL-TA-031", "QĐ 31/GL"), idempotencyKey: key);
        Assert.Equal(HttpStatusCode.OK, replay);
        OpenApiContract.AssertResponse("/admin/restrictions", "post", 200, replayBody);
        Assert.Equal("true", replayHeaders.GetValues("Idempotent-Replay").Single());
        Assert.Equal(1L, await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.parcel_restriction WHERE parcel_id = @p", ("p", Seed.ParcelRestrictCreate)));

        // Cùng khoá, nội dung khác: IDEMPOTENCY_KEY_REUSED. Khoá khác, trùng số văn bản: CONFLICT_DUPLICATE (QT-R4).
        var (reused, reusedBody, _, _) = await SendAsync(officer, HttpMethod.Post, "/api/v1/admin/restrictions", CreateForm("GL-TA-031", "QĐ 31/GL", "Toà án khác (giả lập)"), idempotencyKey: key);
        Assert.Equal(HttpStatusCode.Conflict, reused);
        OpenApiContract.AssertError(reusedBody, "IDEMPOTENCY_KEY_REUSED");
        var (dup, dupBody, _, _) = await SendAsync(officer, HttpMethod.Post, "/api/v1/admin/restrictions", CreateForm("GL-TA-031", "QĐ 31/GL"), idempotencyKey: key + "-2");
        Assert.Equal(HttpStatusCode.Conflict, dup);
        OpenApiContract.AssertResponse("/admin/restrictions", "post", 409, dupBody);
        OpenApiContract.AssertError(dupBody, "CONFLICT_DUPLICATE");

        // Gỡ: thiếu If-Match, thiếu chữ ký, sai phiên bản đều bị chặn; đúng thì thửa mở lại.
        var url = $"/api/v1/admin/restrictions/{id:D}/release";
        var (noIfMatch, noIfMatchBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(ReleaseBody()));
        Assert.Equal(HttpStatusCode.BadRequest, noIfMatch);
        OpenApiContract.AssertError(noIfMatchBody, "VALIDATION_FAILED");
        var unsigned = ReleaseBody();
        unsigned.Remove("signature");
        var (noSig, noSigBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(unsigned), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.Forbidden, noSig);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}/release", "post", 403, noSigBody);
        OpenApiContract.AssertError(noSigBody, "AUTH_SIGNATURE_REQUIRED");
        var (stale, staleBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(ReleaseBody()), ifMatch: "\"7\"");
        Assert.Equal(HttpStatusCode.Conflict, stale);
        OpenApiContract.AssertError(staleBody, "CONFLICT_STALE_VERSION");

        var (released, releasedBody, releasedRoot, _) = await SendAsync(officer, HttpMethod.Post, url, Json(ReleaseBody()), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.OK, released);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}/release", "post", 200, releasedBody);
        Assert.Equal("released", releasedRoot.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal("tradable", await TradeStatusAsync(Seed.ParcelRestrictCreate));
        var releaseAudit = JsonNode.Parse((await AuditAsync("restriction.release", id))!)!;
        Assert.Equal("restriction_remove", releaseAudit["ledger_record"]!["record_type"]!.GetValue<string>());
        // Hai quyết định trên cùng văn bản (ghi nhận rồi gỡ): record_id khác nhau, khác id văn bản.
        Assert.NotEqual(createRecordId, releaseAudit["ledger_record"]!["record_id"]!.GetValue<string>());
        Assert.NotEqual(id.ToString("D"), releaseAudit["ledger_record"]!["record_id"]!.GetValue<string>());
        Assert.Equal("SIG-GIA-LAP-1", releaseAudit["details"]!["signature_id"]!.GetValue<string>());
        var releasedEvent = await EventAsync("gddd.domain.restriction", "restriction.released", "restriction_id", id.ToString("D"));
        EventSchemas.AssertValid(releasedEvent);
        Assert.Equal(FakeOfficerAccess.OfficerTa.ToString("D"), JsonNode.Parse(releasedEvent)!["payload"]!["released_by"]!.GetValue<string>());

        // Chữ ký kiểm qua document-service VerifySignature trên đúng nội dung dạng chuẩn (QT-R7): gửi cả
        // signed_digest lẫn signed_object; máy chủ giả lập tự băm signed_object bằng Gddd.Signing và so.
        var signed = LandParcel.Application.Commands.RestrictionCommands.ReleaseDigest(id, "\"1\"", ReleaseBody());
        var sent = fx.Grpc.Documents.Received["SIG-GIA-LAP-1"];
        Assert.Equal(signed.Digest, sent.SignedDigest.ToByteArray());
        Assert.Equal("restriction.release", sent.SignedObject.ActionCode);
        Assert.Equal("parcel_restriction", sent.SignedObject.TargetType);
        Assert.Equal(id.ToString("D"), sent.SignedObject.TargetId);
        Assert.Equal("1", sent.SignedObject.TargetVersion);
        Assert.DoesNotContain("signature", sent.SignedObject.BodyJson, StringComparison.Ordinal);
        Assert.Equal(signed.Canonical, releaseAudit["details"]!["signed_payload"]!.GetValue<string>());
        Assert.Equal(signed.DigestHex, releaseAudit["details"]!["signed_digest_sha256"]!.GetValue<string>());
        Assert.Equal("jcs-v1", releaseAudit["details"]!["signed_payload_canonicalization"]!.GetValue<string>());

        // Gỡ lần hai: 422 RESTRICTION_INVALID_TRANSITION (QT-R6).
        var (again, againBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(ReleaseBody()), ifMatch: "\"2\"");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}/release", "post", 422, againBody);
        OpenApiContract.AssertError(againBody, "RESTRICTION_INVALID_TRANSITION");

        // Hai lần đổi trade_status (tradable → restricted → tradable), mỗi lần một parcel.trade_status_changed đúng schema.
        Assert.Equal(2L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'parcel.trade_status_changed' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelRestrictCreate.ToString("D"))));
        var back = await KafkaEvents.FindAsync(fx.KafkaBootstrap, "gddd.domain.parcel",
            n => n["event_name"]?.GetValue<string>() == "parcel.trade_status_changed"
                && n["payload"]?["parcel_id"]?.GetValue<string>() == Seed.ParcelRestrictCreate.ToString("D")
                && n["payload"]?["to_status"]?.GetValue<string>() == "tradable",
            TimeSpan.FromSeconds(60));
        EventSchemas.AssertValid(back);
        Assert.Equal("restricted", JsonNode.Parse(back)!["payload"]!["from_status"]!.GetValue<string>());
    }

    private static JsonObject SignedRelease(string signatureId)
    {
        var body = ReleaseBody("Đã có văn bản giải chấp của ngân hàng (giả lập).");
        body["signature"]!["signature_id"] = signatureId;
        return body;
    }

    [Fact]
    public async Task Invalid_or_unverifiable_signature_never_releases()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var url = $"/api/v1/admin/restrictions/{Seed.RestrictionSignature:D}/release";

        // Chữ ký sai: 403 AUTH_SIGNATURE_INVALID (docs/04 mục 1.5, task T2.C3), không phải AUTH_SIGNATURE_REQUIRED.
        var (invalid, invalidBody, invalidRoot, _) = await SendAsync(officer, HttpMethod.Post, url, Json(SignedRelease("sig-invalid")), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.Forbidden, invalid);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}/release", "post", 403, invalidBody);
        OpenApiContract.AssertError(invalidBody, "AUTH_SIGNATURE_INVALID");
        Assert.Equal("certificate_revoked", invalidRoot.GetProperty("error").GetProperty("details")[0].GetProperty("issue").GetString());

        // Không kiểm được (CA, OCSP): 502 INTEGRATION_UNAVAILABLE.
        var (unavailable, unavailableBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(SignedRelease("sig-unavailable")), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.BadGateway, unavailable);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}/release", "post", 502, unavailableBody);
        OpenApiContract.AssertError(unavailableBody, "INTEGRATION_UNAVAILABLE");

        // If-Match yếu W/"1" chuẩn hoá thành target_version "1" (docs/09 mục 9.4a); "*" không phải số phiên bản: 400.
        var (weak, weakBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(SignedRelease("sig-invalid")), ifMatch: "W/\"1\"");
        Assert.Equal(HttpStatusCode.Forbidden, weak);
        OpenApiContract.AssertError(weakBody, "AUTH_SIGNATURE_INVALID");
        Assert.Equal("1", fx.Grpc.Documents.Received["sig-invalid"].SignedObject.TargetVersion);
        var (star, starBody, _, _) = await SendAsync(officer, HttpMethod.Post, url, Json(SignedRelease("sig-star")), ifMatch: "*");
        Assert.Equal(HttpStatusCode.BadRequest, star);
        OpenApiContract.AssertError(starBody, "VALIDATION_FAILED");
        Assert.Contains("invalid_format", starBody, StringComparison.Ordinal);
        Assert.False(fx.Grpc.Documents.Received.ContainsKey("sig-star"));

        // Cả hai: văn bản và thửa giữ nguyên, không ghi kiểm toán gỡ chặn.
        Assert.Equal("active", await fx.ScalarAsync<string>("SELECT status::text FROM land_parcel.parcel_restriction WHERE id = @id", ("id", Seed.RestrictionSignature)));
        Assert.Equal(1, await fx.ScalarAsync<int>("SELECT version FROM land_parcel.parcel_restriction WHERE id = @id", ("id", Seed.RestrictionSignature)));
        Assert.Equal("restricted", await TradeStatusAsync(Seed.ParcelRestrictSignature));
        Assert.Null(await AuditAsync("restriction.release", Seed.RestrictionSignature));

        // Digest gửi đi là SHA-256 của JCS, ràng vào version trong If-Match.
        Assert.Equal(
            LandParcel.Application.Commands.RestrictionCommands.ReleaseDigest(Seed.RestrictionSignature, "\"1\"", SignedRelease("sig-invalid")).Digest,
            fx.Grpc.Documents.Received["sig-invalid"].SignedDigest.ToByteArray());
    }

    [Fact]
    public async Task Patch_sets_affected_area_and_conditions_and_list_filters_by_document_no()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var key = "kiem-thu-" + Guid.NewGuid().ToString("N");
        var (created, _, createdRoot, _) = await SendAsync(officer, HttpMethod.Post, "/api/v1/admin/restrictions",
            CreateForm("GL-TA-034", "QĐ-PATCH/GL-ABC"), idempotencyKey: key);
        Assert.Equal(HttpStatusCode.Created, created);
        var id = createdRoot.GetProperty("data").GetProperty("id").GetString();
        var url = $"/api/v1/admin/restrictions/{id}";

        // partial_limit thiếu diện tích: 400; kèm diện tích và điều kiện mới: 200.
        var (missing, missingBody, _, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject { ["impact"] = "partial_limit" }), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.BadRequest, missing);
        Assert.Contains("required_for_partial_limit", missingBody, StringComparison.Ordinal);
        var (patched, patchedBody, patchedRoot, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject
        {
            ["impact"] = "partial_limit",
            ["affected_area_m2"] = 20.25,
            ["affects_condition"] = new JsonArray("no_seizure"),
        }), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.OK, patched);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}", "patch", 200, patchedBody);
        var data = patchedRoot.GetProperty("data");
        Assert.Equal(20.25m, data.GetProperty("affected_area_m2").GetDecimal());
        Assert.Equal("no_seizure", data.GetProperty("affects_condition")[0].GetString());
        var audit = JsonNode.Parse((await AuditAsync("restriction.update", Guid.Parse(id!)))!)!;
        Assert.Contains("affected_area_m2", audit["details"]!["changed_fields"]!.AsArray().Select(n => n!.GetValue<string>()));

        // document_no: khớp một phần, không phân biệt hoa thường; meta.by_type theo restriction_type.
        var (list, listBody, listRoot, _) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/restrictions?document_no=patch/gl-abc");
        Assert.Equal(HttpStatusCode.OK, list);
        OpenApiContract.AssertResponse("/admin/restrictions", "get", 200, listBody);
        Assert.Equal(id, Assert.Single(listRoot.GetProperty("data").EnumerateArray()).GetProperty("id").GetString());
        var byType = listRoot.GetProperty("meta").GetProperty("by_type");
        Assert.True(byType.GetProperty("court_order").GetInt32() >= 1);
        Assert.True(byType.GetProperty("mortgage").GetInt32() >= 1);
        var (wildcard, _, wildcardRoot, _) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/restrictions?document_no=%25%25");
        Assert.Equal(HttpStatusCode.OK, wildcard);
        Assert.Empty(wildcardRoot.GetProperty("data").EnumerateArray()); // % là ký tự thường, không phải ký tự đại diện
        var (tooShort, tooShortBody, _, _) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/restrictions?document_no=Q");
        Assert.Equal(HttpStatusCode.BadRequest, tooShort);
        OpenApiContract.AssertError(tooShortBody, "VALIDATION_FAILED");

        // Phạm vi: cán bộ phường khác không thấy văn bản dù khớp số.
        var (other, _, otherRoot, _) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerNk), HttpMethod.Get, "/api/v1/admin/restrictions?document_no=PATCH/GL-ABC");
        Assert.Equal(HttpStatusCode.OK, other);
        Assert.Empty(otherRoot.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task Officer_of_commune_A_cannot_see_or_act_on_restrictions_of_B()
    {
        var ta = fx.Officer(FakeOfficerAccess.OfficerTa);
        var (status, body, root, _) = await SendAsync(ta, HttpMethod.Get, "/api/v1/admin/restrictions?page_size=100");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/restrictions", "get", 200, body);
        var ids = root.GetProperty("data").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        Assert.Contains(Seed.RestrictionPending.ToString("D"), ids);
        Assert.DoesNotContain(Seed.RestrictionNk.ToString("D"), ids);

        var (filtered, _, filteredRoot, _) = await SendAsync(ta, HttpMethod.Get, "/api/v1/admin/restrictions?parcel_code=GL-NK-041");
        Assert.Equal(HttpStatusCode.OK, filtered);
        Assert.Empty(filteredRoot.GetProperty("data").EnumerateArray());

        var (get, getBody, _, _) = await SendAsync(ta, HttpMethod.Get, $"/api/v1/admin/restrictions/{Seed.RestrictionNk:D}");
        Assert.Equal(HttpStatusCode.NotFound, get);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}", "get", 404, getBody);

        var (release, releaseBody, _, _) = await SendAsync(ta, HttpMethod.Post, $"/api/v1/admin/restrictions/{Seed.RestrictionNk:D}/release", Json(ReleaseBody()), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.NotFound, release);
        OpenApiContract.AssertError(releaseBody, "NOT_FOUND");
        Assert.Equal("active", await fx.ScalarAsync<string>("SELECT status::text FROM land_parcel.parcel_restriction WHERE id = @id", ("id", Seed.RestrictionNk)));

        // Ghi nhận trên thửa ngoài phạm vi: báo như không có thửa, không lộ sự tồn tại.
        var (create, createBody, _, _) = await SendAsync(ta, HttpMethod.Post, "/api/v1/admin/restrictions", CreateForm("GL-NK-041", "QĐ NGOAI-PV"), idempotencyKey: Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.BadRequest, create);
        OpenApiContract.AssertResponse("/admin/restrictions", "post", 400, createBody);
        Assert.Contains("not_found", createBody, StringComparison.Ordinal);

        // Cán bộ phường B thấy văn bản của mình.
        var (nk, nkBody, _, _) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerNk), HttpMethod.Get, $"/api/v1/admin/restrictions/{Seed.RestrictionNk:D}");
        Assert.Equal(HttpStatusCode.OK, nk);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}", "get", 200, nkBody);
    }

    [Fact]
    public async Task Permissions_follow_chapter_06()
    {
        var receiving = fx.Officer(FakeOfficerAccess.OfficerReceivingTa);
        var (list, _, _, _) = await SendAsync(receiving, HttpMethod.Get, "/api/v1/admin/restrictions");
        Assert.Equal(HttpStatusCode.OK, list); // parcel.read

        var (create, body, _, _) = await SendAsync(receiving, HttpMethod.Post, "/api/v1/admin/restrictions", CreateForm("GL-TA-031", "QĐ KHONG-QUYEN"), idempotencyKey: Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Forbidden, create);
        OpenApiContract.AssertResponse("/admin/restrictions", "post", 403, body);
        OpenApiContract.AssertError(body, "PERMISSION_DENIED");

        var (release, releaseBody, _, _) = await SendAsync(receiving, HttpMethod.Post, $"/api/v1/admin/restrictions/{Seed.RestrictionPending:D}/release", Json(ReleaseBody()), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.Forbidden, release);
        OpenApiContract.AssertError(releaseBody, "PERMISSION_DENIED");

        var (none, _, _, _) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerNoPermission), HttpMethod.Get, "/api/v1/admin/restrictions/summary");
        Assert.Equal(HttpStatusCode.Forbidden, none);

        var (anonymous, _, _, _) = await SendAsync(fx.Client(), HttpMethod.Get, "/api/v1/admin/restrictions");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous);
    }

    [Fact]
    public async Task Pending_review_from_ilis_is_never_auto_released_and_officer_confirms_or_releases()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var url = $"/api/v1/admin/restrictions/{Seed.RestrictionPending:D}";

        // Trạng thái khác active không đặt được qua PATCH (gỡ phải qua /release có chữ ký).
        var (bad, badBody, _, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject { ["status"] = "released" }), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}", "patch", 400, badBody);

        var (confirm, body, root, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject { ["status"] = "active" }), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.OK, confirm);
        OpenApiContract.AssertResponse("/admin/restrictions/{id}", "patch", 200, body);
        Assert.Equal("active", root.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal("restricted", await TradeStatusAsync(Seed.ParcelRestrictPending));
        var audit = JsonNode.Parse((await AuditAsync("restriction.confirm_in_force", Seed.RestrictionPending))!)!;
        Assert.Equal("restriction_add", audit["ledger_record"]!["record_type"]!.GetValue<string>());

        // Văn bản iLIS chỉ đọc: sửa nội dung bị chặn.
        var (readOnly, readOnlyBody, _, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject { ["document_no"] = "KHAC" }), ifMatch: "\"2\"");
        Assert.Equal(HttpStatusCode.BadRequest, readOnly);
        Assert.Contains("ilis_sync_read_only", readOnlyBody, StringComparison.Ordinal);

        // Thân PATCH theo RestrictionUpdateRequest: trường ngoài lược đồ (kể cả trường chỉ đọc) là 400.
        var (extra, extraBody, _, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject { ["version"] = 2 }), ifMatch: "\"2\"");
        Assert.Equal(HttpStatusCode.BadRequest, extra);
        Assert.Contains("unknown_field", extraBody, StringComparison.Ordinal);

        var (released, _, _, _) = await SendAsync(officer, HttpMethod.Post, url + "/release", Json(ReleaseBody("Đã xác minh với cơ quan thi hành án (giả lập).")), ifMatch: "\"2\"");
        Assert.Equal(HttpStatusCode.OK, released);
        Assert.Equal("tradable", await TradeStatusAsync(Seed.ParcelRestrictPending));

        // Văn bản đã gỡ không trở lại active qua PATCH: 422 RESTRICTION_INVALID_TRANSITION.
        var (reactivate, reactivateBody, _, _) = await SendAsync(officer, HttpMethod.Patch, url, Json(new JsonObject { ["status"] = "active" }), ifMatch: "\"3\"");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reactivate);
        OpenApiContract.AssertError(reactivateBody, "RESTRICTION_INVALID_TRANSITION");
    }

    [Fact]
    public async Task Expiry_job_marks_expired_without_releasing_and_parcel_stays_restricted()
    {
        var job = fx.Factory.Services.GetRequiredService<RestrictionExpiryJob>();

        // Tác vụ nền có thể đang chạy lúc khởi động cùng lúc với lần gọi này; khoá lạc quan để một bên thắng,
        // bên thua nhận CONFLICT_STALE_VERSION. Gọi lại thì kết quả phải như nhau.
        try
        {
            await job.RunOnceAsync(Ct);
        }
        catch (Gddd.Errors.GdddException ex) when (ex.Code == Gddd.Errors.ErrorCodes.ConflictStaleVersion)
        {
            await job.RunOnceAsync(Ct);
        }

        Assert.Equal("expired", await fx.ScalarAsync<string>("SELECT status::text FROM land_parcel.parcel_restriction WHERE id = @id", ("id", Seed.RestrictionExpiry)));
        Assert.Null(await fx.ScalarAsync<DateTime?>("SELECT released_at FROM land_parcel.parcel_restriction WHERE id = @id", ("id", Seed.RestrictionExpiry)));
        Assert.Equal("restricted", await TradeStatusAsync(Seed.ParcelRestrictExpiry));
        var audit = JsonNode.Parse((await AuditAsync("restriction.mark_expired", Seed.RestrictionExpiry))!)!;
        Assert.Equal("needs_review", audit["result"]!.GetValue<string>());
        await job.RunOnceAsync(Ct); // chạy lại không đánh dấu lần hai
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'restriction.mark_expired' AND payload->>'target_id' = @t",
            ("t", Seed.RestrictionExpiry.ToString("D"))));
    }

    [Fact]
    public async Task Summary_and_sources_match_contract()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var (summary, summaryBody, _, _) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/restrictions/summary");
        Assert.Equal(HttpStatusCode.OK, summary);
        OpenApiContract.AssertResponse("/admin/restrictions/summary", "get", 200, summaryBody);

        var (sources, sourcesBody, root, _) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/restrictions/sources");
        Assert.Equal(HttpStatusCode.OK, sources);
        OpenApiContract.AssertResponse("/admin/restrictions/sources", "get", 200, sourcesBody);
        Assert.Equal(6, root.GetProperty("data").GetArrayLength());

        var (invalid, invalidBody, _, _) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/restrictions?status=district");
        Assert.Equal(HttpStatusCode.BadRequest, invalid);
        OpenApiContract.AssertError(invalidBody, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Grpc_get_parcel_by_code_matches_exactly_and_returns_source_updated_at()
    {
        using var channel = GrpcChannel.ForAddress(fx.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fx.Factory.Server.CreateHandler() });
        var client = new LandParcelService.LandParcelServiceClient(channel);

        var byCode = await client.GetParcelByCodeAsync(new GetParcelByCodeRequest { ParcelCode = "GL-TA-001" }, cancellationToken: Ct);
        Assert.Equal(Seed.ParcelTa1.ToString("D"), byCode.Parcel.Id);
        Assert.Equal("GL-CERT-001", Assert.Single(byCode.Certificates).CertificateNo);

        var withSource = await client.GetParcelByCodeAsync(new GetParcelByCodeRequest { ParcelCode = "GL-TA-031" }, cancellationToken: Ct);
        Assert.Null(withSource.Parcel.SourceUpdatedAt); // không có giá trị thì không gửi, không lấy synced_at thay

        var ex = await Assert.ThrowsAsync<Grpc.Core.RpcException>(async () =>
            await client.GetParcelByCodeAsync(new GetParcelByCodeRequest { ParcelCode = "gl-ta-001" }, cancellationToken: Ct));
        Assert.Equal(Grpc.Core.StatusCode.NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task Public_planning_reads_affected_area_from_public_view()
    {
        using var response = await fx.Client().GetAsync(new Uri("/api/v1/map/parcels/GL-TA-031/planning", UriKind.Relative), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        OpenApiContract.AssertResponse("/map/parcels/{parcel_code}/planning", "get", 200, body);
        using var doc = JsonDocument.Parse(body);
        var data = doc.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("is_affected").GetBoolean());
        Assert.Equal(12.5m, data.GetProperty("planning_affected_area_m2").GetDecimal());
    }
}
