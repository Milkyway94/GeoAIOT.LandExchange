using System.Net;
using System.Text;
using System.Text.Json;
using Gddd.Integrationgateway.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using LandParcel.Application.Commands;
using CommonV1 = Gddd.Common.V1;
using LandParcelV1 = Gddd.Landparcel.V1;

namespace LandParcel.IntegrationTests;

/// <summary>
/// POST /admin/parcels/{id}/resync: đọc iLIS qua IlisService.GetIlisParcelSnapshot của integration-gateway (giả lập qua
/// gRPC thật), áp bằng cùng logic ảnh dữ liệu iLIS, quyền parcel.sync.trigger, phạm vi dữ liệu ở tầng truy vấn, kiểm toán
/// qua outbox, phát lại theo Idempotency-Key, 502 khi gateway không phản hồi. Dữ liệu giả lập.
/// </summary>
public sealed class ParcelResyncTests(ServiceFixture fx)
{
    private const string Path = "/admin/parcels/{id}/resync";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(HttpStatusCode Status, string Body, JsonElement Root, bool Replayed)> PostAsync(
        HttpClient client, Guid parcelId, string body = "{}", string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/admin/parcels/{parcelId:D}/resync", UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
        return (response.StatusCode, text, doc.RootElement.Clone(), response.Headers.Contains("Idempotent-Replay"));
    }

    private static GetIlisParcelSnapshotResponse Snapshot(string ilisParcelId, string mapSheetNo, string parcelNo, string address, string ownerName, string ownerHash)
    {
        var response = new GetIlisParcelSnapshotResponse
        {
            FetchedAt = Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero)),
            Parcel = new IlisParcel
            {
                IlisParcelId = ilisParcelId,
                MapSheetNo = mapSheetNo,
                ParcelNo = parcelNo,
                AdminUnitCode = "92TA",
                AddressText = address,
                AreaM2 = "100.40",
                LandTypeCode = "ODT",
                TermType = CommonV1.LandUseTermType.Indefinite,
            },
        };
        response.LandUsers.Add(new IlisLandUser
        {
            OwnerKind = CommonV1.PartyKind.Citizen,
            FullName = ownerName,
            NationalIdHash = ByteString.CopyFrom(Convert.FromHexString(ownerHash)),
        });
        return response;
    }

    private Task<long> AuditCountAsync(Guid parcelId, string outcome) => fx.ScalarAsync<long>(
        "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_resync' " +
        "AND payload->>'target_id' = @p AND payload->'details'->>'outcome' = @o",
        ("p", parcelId.ToString("D")), ("o", outcome));

    [Fact]
    public async Task Resync_applies_ilis_snapshot_audits_with_ledger_and_replays_by_idempotency_key()
    {
        // Arrange: iLIS cấp giấy mới, giấy cũ chuyển replaced; chủ sử dụng, diện tích, phường xã khớp bản sao.
        var snapshot = Snapshot(Seed.IlisResyncApply, "60", "61", "Số 61A đường Giả Lập", "Võ Thị Giả Lập", Seed.ResyncOwnerHash);
        snapshot.Certificates.Add(new IlisCertificate
        {
            IlisCertificateId = "GL-ILIS-CERT-61",
            CertificateNo = "GL-CERT-061",
            Status = LandParcelV1.CertificateStatus.Replaced,
            ReplacedByCertificateNo = "GL-CERT-061-MOI",
        });
        snapshot.Certificates.Add(new IlisCertificate
        {
            IlisCertificateId = "GL-ILIS-CERT-61-MOI",
            CertificateNo = "GL-CERT-061-MOI",
            IssuedDate = new CommonV1.CalendarDate { Year = 2026, Month = 12, Day = 18 },
            Status = LandParcelV1.CertificateStatus.Issued,
        });
        fx.Grpc.Ilis.Snapshots[Seed.IlisResyncApply] = snapshot;
        var errorRowsBefore = await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.sync_error_queue");
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var key = Guid.NewGuid().ToString("D");

        // Act
        var (status, body, root, replayed) = await PostAsync(officer, Seed.ParcelResyncApply, idempotencyKey: key);

        // Assert: phản hồi theo hợp đồng.
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse(Path, "post", 200, body);
        Assert.False(replayed);
        var data = root.GetProperty("data");
        Assert.Equal(Seed.ParcelResyncApply.ToString("D"), data.GetProperty("parcel_id").GetString());
        Assert.Equal(ParcelResyncOutcome.Applied, data.GetProperty("outcome").GetString());
        Assert.Equal("matched", data.GetProperty("sync_status").GetString());
        var changed = data.GetProperty("changed_fields").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("address_text", changed);
        Assert.Contains("certificates", changed);
        Assert.Empty(data.GetProperty("conflicts").EnumerateArray());
        Assert.DoesNotContain("Võ Thị", body, StringComparison.Ordinal);

        // Bản sao theo iLIS; source_updated_at không bị ghi null (hợp đồng gRPC chưa có trường này).
        var id = ("id", (object)Seed.ParcelResyncApply);
        Assert.Equal("Số 61A đường Giả Lập", await fx.ScalarAsync<string>("SELECT address_text FROM shared.land_parcel WHERE id = @id", id));
        Assert.NotNull(await fx.ScalarAsync<DateTime?>("SELECT source_updated_at::timestamp FROM shared.land_parcel WHERE id = @id", id));
        Assert.Equal("replaced", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.certificate WHERE parcel_id = @id AND certificate_no = 'GL-CERT-061'", id));
        Assert.Equal("issued", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.certificate WHERE parcel_id = @id AND certificate_no = 'GL-CERT-061-MOI'", id));
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.certificate o JOIN land_parcel.certificate n ON o.replaced_by_id = n.id " +
            "WHERE o.parcel_id = @id AND o.certificate_no = 'GL-CERT-061' AND n.certificate_no = 'GL-CERT-061-MOI'", id));

        // Kiểm toán qua outbox kèm người quyết định và ghi mốc legal_data_change; parcel.synced có mã suy từ khoá.
        var audit = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_resync' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelResyncApply.ToString("D")));
        Assert.NotNull(audit);
        using (var doc = JsonDocument.Parse(audit))
        {
            var auditRoot = doc.RootElement;
            Assert.Equal("verification_officer", auditRoot.GetProperty("actor_role_code").GetString());
            Assert.Equal("legal_data_change", auditRoot.GetProperty("ledger_record").GetProperty("record_type").GetString());
            Assert.DoesNotContain("Võ Thị", auditRoot.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Equal(FakeOfficerAccess.OfficerTa, await fx.ScalarAsync<Guid>(
            "SELECT actor_id FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_resync' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelResyncApply.ToString("D"))));

        var syncedId = IlisSnapshotCommands.DedupEventId(ParcelResyncCommands.IdFor(FakeOfficerAccess.OfficerTa, key));
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE id = @e AND event_name = 'parcel.synced'", ("e", syncedId)));

        // iLIS là nguồn gốc: không ghi hàng đợi lỗi đồng bộ (bảng của integration-gateway), không ghi ngược.
        Assert.Equal(errorRowsBefore, await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.sync_error_queue"));

        // Gửi lại cùng Idempotency-Key: phát lại, không gọi iLIS lần hai, không ghi thêm.
        var calls = fx.Grpc.Ilis.SnapshotCalls[Seed.IlisResyncApply];
        var (replayStatus, replayBody, replayRoot, isReplay) = await PostAsync(officer, Seed.ParcelResyncApply, idempotencyKey: key);
        Assert.Equal(HttpStatusCode.OK, replayStatus);
        OpenApiContract.AssertResponse(Path, "post", 200, replayBody);
        Assert.True(isReplay);
        Assert.Equal(changed, replayRoot.GetProperty("data").GetProperty("changed_fields").EnumerateArray().Select(e => e.GetString()).ToList());
        Assert.Equal(calls, fx.Grpc.Ilis.SnapshotCalls[Seed.IlisResyncApply]);
        Assert.Equal(1L, await AuditCountAsync(Seed.ParcelResyncApply, ParcelResyncOutcome.Applied));
    }

    [Fact]
    public async Task Resync_with_owner_mismatch_does_not_apply_and_returns_conflicts()
    {
        // Arrange: tên chủ sử dụng trên iLIS khác bản sao (dấu hiệu e_mismatch_owner).
        var snapshot = Snapshot(Seed.IlisResyncConflict, "60", "62", "Số 62B đường Giả Lập", "Người Khác Giả Lập", Seed.ResyncOwnerHash);
        snapshot.Certificates.Add(new IlisCertificate
        {
            IlisCertificateId = "GL-ILIS-CERT-62",
            CertificateNo = "GL-CERT-062",
            Status = LandParcelV1.CertificateStatus.Issued,
        });
        fx.Grpc.Ilis.Snapshots[Seed.IlisResyncConflict] = snapshot;

        // Act
        var (status, body, root, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerTa), Seed.ParcelResyncConflict);

        // Assert: không tự hoà giải, bản sao giữ nguyên, kiểm toán cần xem xét, không ghi mốc.
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse(Path, "post", 200, body);
        var data = root.GetProperty("data");
        Assert.Equal(ParcelResyncOutcome.ConflictDetected, data.GetProperty("outcome").GetString());
        Assert.Contains(data.GetProperty("conflicts").EnumerateArray(), c => c.GetProperty("field").GetString() == "owners");
        Assert.Empty(data.GetProperty("changed_fields").EnumerateArray());
        Assert.DoesNotContain("Người Khác", body, StringComparison.Ordinal);
        var id = ("id", (object)Seed.ParcelResyncConflict);
        Assert.Equal("Số 62 đường Giả Lập", await fx.ScalarAsync<string>("SELECT address_text FROM shared.land_parcel WHERE id = @id", id));
        Assert.Equal(1L, await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.parcel_owner WHERE parcel_id = @id AND valid_to IS NULL", id));
        Assert.Equal(0L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'parcel.synced' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelResyncConflict.ToString("D"))));
        Assert.Equal(1L, await AuditCountAsync(Seed.ParcelResyncConflict, ParcelResyncOutcome.ConflictDetected));
        Assert.Equal("needs_review", await fx.ScalarAsync<string>(
            "SELECT payload->>'result' FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_resync' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelResyncConflict.ToString("D"))));
        Assert.Null(await fx.ScalarAsync<string>(
            "SELECT payload->>'ledger_record' FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_resync' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelResyncConflict.ToString("D"))));
    }

    [Fact]
    public async Task Resync_of_parcel_outside_scope_is_not_found_and_does_not_call_ilis()
    {
        var callsBefore = fx.Grpc.Ilis.SnapshotCalls.Values.Sum();

        var (status, body, _, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerNk), Seed.ParcelResyncApply);

        Assert.Equal(HttpStatusCode.NotFound, status);
        OpenApiContract.AssertResponse(Path, "post", 404, body);
        OpenApiContract.AssertError(body, "NOT_FOUND");
        Assert.Equal(callsBefore, fx.Grpc.Ilis.SnapshotCalls.Values.Sum());
    }

    [Fact]
    public async Task Resync_without_sync_trigger_permission_is_forbidden()
    {
        var (status, body, _, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerReceivingTa), Seed.ParcelResyncApply);

        Assert.Equal(HttpStatusCode.Forbidden, status);
        OpenApiContract.AssertResponse(Path, "post", 403, body);
        OpenApiContract.AssertError(body, "PERMISSION_DENIED");
    }

    [Fact]
    public async Task Resync_when_gateway_unavailable_returns_502_and_writes_nothing()
    {
        var (status, body, _, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerTa), Seed.ParcelResyncUnavailable);

        // 502 chưa khai trong hợp đồng của đường này (ghi ở "Cần sửa hợp đồng"): chỉ kiểm vỏ lỗi chung.
        Assert.Equal(HttpStatusCode.BadGateway, status);
        OpenApiContract.AssertError(body, "INTEGRATION_UNAVAILABLE");
        Assert.Equal(0L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE payload->>'target_id' = @p OR payload->>'parcel_id' = @p",
            ("p", Seed.ParcelResyncUnavailable.ToString("D"))));
    }

    [Fact]
    public async Task Resync_of_parcel_with_reported_mismatch_is_rejected_as_data_locked()
    {
        var callsBefore = fx.Grpc.Ilis.SnapshotCalls.GetValueOrDefault(Seed.IlisResyncLocked);

        var (status, body, _, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerTa), Seed.ParcelResyncLocked);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        OpenApiContract.AssertResponse(Path, "post", 422, body);
        OpenApiContract.AssertError(body, "PARCEL_DATA_LOCKED");
        Assert.Equal(callsBefore, fx.Grpc.Ilis.SnapshotCalls.GetValueOrDefault(Seed.IlisResyncLocked));
    }

    [Fact]
    public async Task Resync_rejects_unknown_body_fields()
    {
        var (status, body, _, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerTa), Seed.ParcelResyncApply, """{"district":"x"}""");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        OpenApiContract.AssertResponse(Path, "post", 400, body);
        OpenApiContract.AssertError(body, "VALIDATION_FAILED");
    }
}
