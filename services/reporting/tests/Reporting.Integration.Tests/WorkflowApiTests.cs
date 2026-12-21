using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Npgsql;

namespace Gddd.Reporting.Integration.Tests;

[Collection(ReportingAppGroup.Name)]
public sealed class WorkflowApiTests(ReportingAppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject ExportBody(string report = "case_by_admin_unit", string format = "csv") => new()
    {
        ["report_code"] = report,
        ["format"] = format,
        ["filters"] = new JsonObject { ["period_from"] = "2026-11-01", ["period_to"] = "2026-11-30" },
        ["purpose"] = "Kiểm thử (giả lập)",
    };

    private static async Task<(HttpStatusCode Status, string Body)> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        }
    }

    [Fact]
    public async Task Small_export_is_completed_and_downloadable_only_by_requester()
    {
        // Ngưỡng giả lập 1 dòng: cán bộ phường có 1 phường trong phạm vi nên tệp nhỏ, sinh ngay.
        var (status, body) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/exports", TestData.StatsWard, JsonContent.Create(ExportBody())));
        Assert.True(status == HttpStatusCode.Created, body + CapturedLog.Dump());
        OpenApiContract.AssertResponse("/admin/exports", "post", 201, body);
        var data = JsonNode.Parse(body)!["data"]!;
        Assert.Equal("completed", data["status"]!.GetValue<string>());
        var id = data["id"]!.GetValue<string>();

        var (otherStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/exports/{id}/download", TestData.StatsCity));
        Assert.Equal(HttpStatusCode.NotFound, otherStatus);

        var (downloadStatus, download) = await ReadAsync(await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/exports/{id}/download", TestData.StatsWard));
        Assert.True(downloadStatus == HttpStatusCode.OK, download);
        var url = JsonNode.Parse(download)!["data"]!["url"]!.GetValue<string>();
        using var http = new HttpClient();
        var bytes = await http.GetByteArrayAsync(new Uri(url), Ct);
        var csv = Encoding.UTF8.GetString(bytes);
        Assert.Contains(TestData.WardA, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(TestData.WardB, csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Large_export_needs_approval_by_another_officer()
    {
        var (status, body) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/exports", TestData.StatsCity, JsonContent.Create(ExportBody(format: "xlsx"))));
        Assert.True(status == HttpStatusCode.Created, body);
        OpenApiContract.AssertResponse("/admin/exports", "post", 201, body);
        var root = JsonNode.Parse(body)!;
        Assert.Equal("EXPORT_APPROVAL_REQUIRED", root["meta"]!["code"]!.GetValue<string>());
        var id = root["data"]!["id"]!.GetValue<string>();

        var (early, _) = await ReadAsync(await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/exports/{id}/download", TestData.StatsCity));
        Assert.NotEqual(HttpStatusCode.OK, early);

        var decision = new JsonObject { ["decision"] = "approve", ["note"] = "Đồng ý (giả lập)" };
        var (selfStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/exports/{id}/approve", TestData.StatsCity, JsonContent.Create(decision)));
        Assert.Equal(HttpStatusCode.Forbidden, selfStatus);

        var (approveStatus, approved) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/exports/{id}/approve", TestData.Leader, JsonContent.Create(decision)));
        Assert.True(approveStatus == HttpStatusCode.OK, approved);
        Assert.Equal("completed", JsonNode.Parse(approved)!["data"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Export_rejects_unknown_filter_and_personal_data_reports_without_permission()
    {
        var body = ExportBody();
        body["filters"]!["citizen_id"] = "x";
        var (status, error) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/exports", TestData.StatsCity, JsonContent.Create(body)));
        Assert.Equal(HttpStatusCode.BadRequest, status);
        OpenApiContract.AssertError(error, "VALIDATION_UNKNOWN_FILTER");

        var (auditStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/exports", TestData.StatsCity, JsonContent.Create(ExportBody("audit_trail"))));
        Assert.Equal(HttpStatusCode.Forbidden, auditStatus);
    }

    [Fact]
    public async Task Case_list_export_counts_then_generates_xlsx_after_approval()
    {
        app.CaseExports.Requests.Clear();
        app.CaseExports.RowCount = 2;
        try
        {
            var body = new JsonObject
            {
                ["report_code"] = "case_list",
                ["format"] = "xlsx",
                ["filters"] = new JsonObject { ["state"] = "received", ["has_risk_flag"] = "low_price", ["officer_id"] = "unassigned" },
                ["purpose"] = "Xuất danh sách hồ sơ (giả lập)",
            };
            var (status, created) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/exports", TestData.StatsCity, JsonContent.Create(body)));
            Assert.True(status == HttpStatusCode.Created, created + CapturedLog.Dump());
            OpenApiContract.AssertResponse("/admin/exports", "post", 201, created);
            var root = JsonNode.Parse(created)!;
            Assert.Equal("EXPORT_APPROVAL_REQUIRED", root["meta"]!["code"]!.GetValue<string>());
            Assert.True(root["data"]!["includes_personal_data"]!.GetValue<bool>());
            Assert.Equal(2, (int)root["data"]!["estimated_record_count"]!);
            var id = root["data"]!["id"]!.GetValue<string>();
            var first = Assert.Single(app.CaseExports.Requests);
            Assert.True(first.CountOnly);
            Assert.Equal(TestData.StatsCity.ToString("D"), first.RequestingOfficerId);
            Assert.Equal("xlsx", first.Format);
            Assert.Contains("unassigned", first.FiltersJson, StringComparison.Ordinal);

            var (early, _) = await ReadAsync(await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/exports/{id}/download", TestData.StatsCity));
            Assert.NotEqual(HttpStatusCode.OK, early);

            var decision = new JsonObject { ["decision"] = "approve", ["note"] = "Đồng ý (giả lập)" };
            var (approveStatus, approved) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/exports/{id}/approve", TestData.Leader, JsonContent.Create(decision)));
            Assert.True(approveStatus == HttpStatusCode.OK, approved + CapturedLog.Dump());
            Assert.Equal("completed", JsonNode.Parse(approved)!["data"]!["status"]!.GetValue<string>());
            Assert.Equal(2, app.CaseExports.Requests.Count);
            Assert.False(app.CaseExports.Requests[1].CountOnly);
            Assert.Equal(first.ExportRequestId, app.CaseExports.Requests[1].ExportRequestId);

            var (downloadStatus, download) = await ReadAsync(await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/exports/{id}/download", TestData.StatsCity));
            Assert.True(downloadStatus == HttpStatusCode.OK, download);
            var url = JsonNode.Parse(download)!["data"]!["url"]!.GetValue<string>();
            using var http = new HttpClient();
            Assert.Equal(app.CaseExports.File, await http.GetByteArrayAsync(new Uri(url), Ct));
        }
        finally
        {
            app.CaseExports.RowCount = 1;
        }
    }

    [Fact]
    public async Task Small_case_list_export_is_completed_immediately()
    {
        app.CaseExports.Requests.Clear();
        app.CaseExports.RowCount = 1;
        var body = new JsonObject
        {
            ["report_code"] = "case_list",
            ["format"] = "xlsx",
            ["filters"] = new JsonObject { ["case_code"] = "HS-GIA-LAP-0001" },
            ["purpose"] = "Xuất danh sách hồ sơ (giả lập)",
        };
        var (status, created) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/exports", TestData.StatsWard, JsonContent.Create(body)));
        Assert.True(status == HttpStatusCode.Created, created + CapturedLog.Dump());
        OpenApiContract.AssertResponse("/admin/exports", "post", 201, created);
        var data = JsonNode.Parse(created)!["data"]!;
        Assert.Equal("completed", data["status"]!.GetValue<string>());
        Assert.Equal(2, app.CaseExports.Requests.Count);
        Assert.True(app.CaseExports.Requests[0].CountOnly);
        Assert.False(app.CaseExports.Requests[1].CountOnly);
        Assert.Equal(TestData.StatsWard.ToString("D"), app.CaseExports.Requests[1].RequestingOfficerId);
    }

    [Fact]
    public async Task Periodic_report_prepare_and_signed_finalize_record_ledger_anchor()
    {
        var id = Guid.NewGuid();
        await using (var connection = new NpgsqlConnection(app.Database.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand("""
                INSERT INTO reporting.periodic_report_schedule (code, name, frequency, due_offset_days, recipient_label, scope_kind)
                VALUES ('bc-gia-lap-' || @suffix, 'Báo cáo quý (giả lập)', 'quarterly', 15, 'Sở (giả lập)', 'city');
                INSERT INTO reporting.periodic_report (id, schedule_code, period_label, period_from, period_to, due_at)
                VALUES (@id, 'bc-gia-lap-' || @suffix, 'Quý 4/2026', '2026-10-01', '2026-12-31', '2027-01-15T16:59:59Z');
                """, connection);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("suffix", id.ToString("N")[..8]);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var (prepStatus, prepared) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/periodic-reports/{id}/prepare", TestData.StatsCity,
            JsonContent.Create(new JsonObject { ["notes"] = "Ghi chú giả lập" }), r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\"")));
        Assert.True(prepStatus == HttpStatusCode.OK, prepared + CapturedLog.Dump());
        OpenApiContract.AssertResponse("/admin/periodic-reports/{id}/prepare", "post", 200, prepared);

        var finalize = new JsonObject { ["signature"] = new JsonObject { ["signature_id"] = "hop-le-1", ["certificate_serial"] = "SERIAL-GIA-LAP" } };
        void Headers(HttpRequestMessage r)
        {
            r.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
            r.Headers.Add("Idempotency-Key", "chot-" + id.ToString("N"));
        }

        var (selfStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/periodic-reports/{id}/finalize", TestData.StatsCity, JsonContent.Create(finalize), Headers));
        Assert.Equal(HttpStatusCode.Forbidden, selfStatus);

        var (finStatus, finalized) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/periodic-reports/{id}/finalize", TestData.Leader, JsonContent.Create(finalize), Headers));
        Assert.True(finStatus == HttpStatusCode.OK, finalized + CapturedLog.Dump());
        OpenApiContract.AssertResponse("/admin/periodic-reports/{id}/finalize", "post", 200, finalized);
        var data = JsonNode.Parse(finalized)!["data"]!;
        Assert.Equal("finalized", data["status"]!.GetValue<string>());
        Assert.Equal("pending", data["anchor"]!["status"]!.GetValue<string>());
        Assert.Single(app.Documents.Requests, r => r.SignatureId == "hop-le-1");

        await using var check = new NpgsqlConnection(app.Database.ConnectionString);
        await check.OpenAsync(Ct);
        await using var query = new NpgsqlCommand(
            "SELECT payload::text FROM reporting.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'periodic_report.finalize'"
            + " AND payload->'ledger_record'->>'record_id' = @id", check);
        query.Parameters.AddWithValue("id", id.ToString("D"));
        var payload = (string?)await query.ExecuteScalarAsync(Ct);
        Assert.NotNull(payload);
        Assert.Contains("periodic_report_finalize", payload, StringComparison.Ordinal);

        await AdjustFinalizedReportAsync(id);
    }

    // Task T4.16 (QT-PP9): bản điều chỉnh của kỳ đã chốt; chốt bản điều chỉnh thì kỳ gốc chuyển adjusted.
    private async Task AdjustFinalizedReportAsync(Guid id)
    {
        var url = $"/api/v1/admin/periodic-reports/{id}/adjustments";
        var reason = new JsonObject { ["adjust_reason"] = "Điều chỉnh số liệu sau rà soát (giả lập)" };
        void Key(HttpRequestMessage r) => r.Headers.Add("Idempotency-Key", "dc-" + id.ToString("N"));

        var (noKey, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, url, TestData.StatsCity, JsonContent.Create(reason)));
        Assert.Equal(HttpStatusCode.BadRequest, noKey);
        var (shortStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, url, TestData.StatsCity,
            JsonContent.Create(new JsonObject { ["adjust_reason"] = "ngắn" }), Key));
        Assert.Equal(HttpStatusCode.BadRequest, shortStatus);
        var (extraStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, url, TestData.StatsCity,
            JsonContent.Create(new JsonObject { ["adjust_reason"] = "Điều chỉnh số liệu sau rà soát", ["status"] = "finalized" }), Key));
        Assert.Equal(HttpStatusCode.BadRequest, extraStatus);

        var (status, body) = await ReadAsync(await app.SendAsync(HttpMethod.Post, url, TestData.StatsCity, JsonContent.Create(reason), Key));
        Assert.True(status == HttpStatusCode.Created, body + CapturedLog.Dump());
        OpenApiContract.AssertResponse("/admin/periodic-reports/{id}/adjustments", "post", 201, body);
        var adjustment = JsonNode.Parse(body)!["data"]!;
        Assert.Equal(id.ToString("D"), adjustment["adjusts_report_id"]!.GetValue<string>());
        Assert.Equal("preparing", adjustment["status"]!.GetValue<string>());
        var adjustmentId = adjustment["id"]!.GetValue<string>();

        // Gọi lại cùng lý do: trả lại bản đang lập; lý do khác khi đã có bản đang lập: 422.
        var (replayStatus, replay) = await ReadAsync(await app.SendAsync(HttpMethod.Post, url, TestData.StatsCity, JsonContent.Create(reason), Key));
        Assert.Equal(HttpStatusCode.Created, replayStatus);
        Assert.Equal(adjustmentId, JsonNode.Parse(replay)!["data"]!["id"]!.GetValue<string>());
        var (secondStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, url, TestData.StatsCity,
            JsonContent.Create(new JsonObject { ["adjust_reason"] = "Một bản điều chỉnh khác (giả lập)" }), Key));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, secondStatus);

        // prepare thiếu If-Match: 400.
        var (noMatch, _) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/periodic-reports/{adjustmentId}/prepare", TestData.StatsCity,
            JsonContent.Create(new JsonObject())));
        Assert.Equal(HttpStatusCode.BadRequest, noMatch);
        var (prepStatus, prepared) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/periodic-reports/{adjustmentId}/prepare", TestData.StatsCity,
            JsonContent.Create(new JsonObject()), r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\"")));
        Assert.True(prepStatus == HttpStatusCode.OK, prepared + CapturedLog.Dump());

        var finalize = new JsonObject { ["signature"] = new JsonObject { ["signature_id"] = "hop-le-dc", ["certificate_serial"] = "SERIAL-GIA-LAP" } };
        var (finStatus, finalized) = await ReadAsync(await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/periodic-reports/{adjustmentId}/finalize", TestData.Leader,
            JsonContent.Create(finalize), r =>
            {
                r.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
                r.Headers.Add("Idempotency-Key", "chot-dc-" + id.ToString("N"));
            }));
        Assert.True(finStatus == HttpStatusCode.OK, finalized + CapturedLog.Dump());
        Assert.Equal("finalized", JsonNode.Parse(finalized)!["data"]!["status"]!.GetValue<string>());

        var (_, original) = await ReadAsync(await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/periodic-reports/{id}", TestData.Leader));
        Assert.Equal("adjusted", JsonNode.Parse(original)!["data"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Data_quality_thresholds_need_if_match_and_reads_use_cdc_queue()
    {
        var (listStatus, list) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/thresholds", TestData.StatsCity));
        Assert.True(listStatus == HttpStatusCode.OK, list);
        OpenApiContract.AssertResponse("/admin/data-quality/thresholds", "get", 200, list);

        var change = new JsonObject { ["value"] = 0.6 };
        var (noMatch, _) = await ReadAsync(await app.SendAsync(HttpMethod.Put, "/api/v1/admin/data-quality/thresholds/area_diff_pct", TestData.StatsCity, JsonContent.Create(change)));
        Assert.Equal(HttpStatusCode.BadRequest, noMatch);

        // QT-DQ3: role thống kê chỉ đọc tổng hợp; danh sách bản ghi lệch bị từ chối.
        var (statsIssues, statsError) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/issues", TestData.StatsCity));
        Assert.Equal(HttpStatusCode.Forbidden, statsIssues);
        OpenApiContract.AssertError(statsError, "PERMISSION_DENIED");

        var (status, body) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/issues", TestData.DataQuality));
        Assert.True(status == HttpStatusCode.OK, body + CapturedLog.Dump());
        OpenApiContract.AssertResponse("/admin/data-quality/issues", "get", 200, body);
        var json = JsonNode.Parse(body)!;
        var rows = json["data"]!.AsArray();
        Assert.Equal(3, rows.Count);
        Assert.Equal(3, (int)json["meta"]!["total_items"]!);
        Assert.NotNull(json["meta"]!["aggregated_at"]);
        var newest = rows[0]!;
        Assert.Equal("00000000-0000-4000-8000-000000110001", newest["id"]!.GetValue<string>());
        Assert.Equal(newest["id"]!.GetValue<string>(), newest["sync_error_id"]!.GetValue<string>());
        Assert.Equal("e_area_diff", newest["issue_code"]!.GetValue<string>());
        Assert.Equal("high", newest["severity"]!.GetValue<string>());
        Assert.Equal("GL-0001", newest["parcel_code"]!.GetValue<string>());
        Assert.Equal("GL001", newest["admin_unit"]!["code"]!.GetValue<string>());
        Assert.Equal("ward", newest["admin_unit"]!["level"]!.GetValue<string>());
        Assert.True(newest["blocks_transaction"]!.GetValue<bool>());
        Assert.Null(newest["platform_value"]);
        Assert.Null(newest["external_value"]);

        var (filteredStatus, filtered) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/issues?issue_code=e_area_diff&severity=high&status=open", TestData.DataQuality));
        Assert.Equal(HttpStatusCode.OK, filteredStatus);
        Assert.Single(JsonNode.Parse(filtered)!["data"]!.AsArray());
        var (byUnitStatus, byUnit) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/issues?admin_unit_code=GL002", TestData.DataQuality));
        Assert.Equal(HttpStatusCode.OK, byUnitStatus);
        Assert.Single(JsonNode.Parse(byUnit)!["data"]!.AsArray());
        var (badStatus, _) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/issues?status=khong-ton-tai", TestData.DataQuality));
        Assert.Equal(HttpStatusCode.BadRequest, badStatus);

        var detailUrl = "/api/v1/admin/data-quality/issues/00000000-0000-4000-8000-000000110001";
        var (detailStatus, detail) = await ReadAsync(await app.SendAsync(HttpMethod.Get, detailUrl, TestData.DataQuality));
        Assert.True(detailStatus == HttpStatusCode.OK, detail);
        OpenApiContract.AssertResponse("/admin/data-quality/issues/{id}", "get", 200, detail);
        Assert.Equal("e_area_diff", JsonNode.Parse(detail)!["data"]!["issue_code"]!.GetValue<string>());
        var (statsDetail, _) = await ReadAsync(await app.SendAsync(HttpMethod.Get, detailUrl, TestData.StatsCity));
        Assert.Equal(HttpStatusCode.Forbidden, statsDetail);
        var (notFound, _) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/issues/00000000-0000-4000-8000-000000119999", TestData.DataQuality));
        Assert.Equal(HttpStatusCode.NotFound, notFound);

        var (summaryStatus, summary) = await ReadAsync(await app.SendAsync(HttpMethod.Get, "/api/v1/admin/data-quality/summary", TestData.StatsCity));
        Assert.True(summaryStatus == HttpStatusCode.OK, summary);
        OpenApiContract.AssertResponse("/admin/data-quality/summary", "get", 200, summary);
        var sum = JsonNode.Parse(summary)!;
        Assert.Equal(2, (int)sum["data"]!["open_issue_count"]!);
        Assert.Equal(1, (int)sum["data"]!["blocking_issue_count"]!);
        Assert.Equal(6, sum["data"]!["by_issue_code"]!.AsArray().Count);
        Assert.Contains(sum["data"]!["trend"]!.AsArray(), t => t!["month"]!.GetValue<string>() == "2026-11" && (int)t["detected_count"]! == 2);
        Assert.NotNull(sum["meta"]!["aggregated_at"]);

        var (resolveStatus, resolveError) = await ReadAsync(await app.SendAsync(HttpMethod.Post, "/api/v1/admin/data-quality/issues/00000000-0000-4000-8000-000000110001/resolve", TestData.DataQuality, JsonContent.Create(new JsonObject())));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resolveStatus);
        OpenApiContract.AssertError(resolveError, "INTEGRATION_NOT_CONNECTED");
    }

    [Fact]
    public async Task Cdc_messages_are_written_to_the_data_lake()
    {
        const string topic = "gddd.shared.transaction_case";
        using (var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = app.KafkaBootstrap }).Build())
        {
            try
            {
                await admin.CreateTopicsAsync([new Confluent.Kafka.Admin.TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }]);
            }
            catch (Confluent.Kafka.Admin.CreateTopicsException)
            {
                // Đã có.
            }
        }

        using (var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = app.KafkaBootstrap }).Build())
        {
            await producer.ProduceAsync(topic, new Message<string, string>
            {
                Key = "{\"id\":\"" + ClickHouseSeed.Case1 + "\"}",
                Value = "{\"payload\":{\"op\":\"u\",\"source\":{\"lsn\":1},\"after\":{\"id\":\"" + ClickHouseSeed.Case1 + "\"}}}",
            }, Ct);
        }

        var deadline = DateTime.UtcNow.AddSeconds(60);
        string? listing = null;
        while (DateTime.UtcNow < deadline)
        {
            listing = await app.ListLakeAsync("cdc/" + topic + "/");
            if (listing.Contains(".ndjson", StringComparison.Ordinal))
            {
                break;
            }

            await Task.Delay(500, Ct);
        }

        Assert.Contains(".ndjson", listing ?? string.Empty, StringComparison.Ordinal);
    }
}
