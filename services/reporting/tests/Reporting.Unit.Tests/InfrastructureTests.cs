using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Reporting.Application;
using Gddd.Reporting.Infrastructure.ClickHouse;
using Gddd.Reporting.Infrastructure.Grpc;
using Gddd.Reporting.Infrastructure.Lake;
using Gddd.Signing;

namespace Gddd.Reporting.Unit.Tests;

public sealed class ClickHouseScopeTests
{
    [Fact]
    public void Scope_filter_is_applied_in_the_query_for_every_kind_of_caller()
    {
        // Luật 10: cán bộ cấp xã chỉ thấy xã mình; luật 9: system_admin không có địa bàn nên không thấy dòng nào.
        var ward = DataScopeContext.ForOfficer(Officers.Statistics, ["statistics_officer"], false, ["GL001"], true);
        Assert.Equal("admin_unit_code IN {scope_units:Array(String)}", ClickHouseReportStore.Scope(ward));
        Assert.Single(ClickHouseReportStore.ScopeParameters(ward));

        var admin = DataScopeContext.ForOfficer(Officers.Admin, [DataScopeContext.SystemAdminRole], false, [], false);
        Assert.Equal("0", ClickHouseReportStore.Scope(admin));
        Assert.Empty(ClickHouseReportStore.ScopeParameters(admin));

        Assert.Equal("1", ClickHouseReportStore.Scope(Officers.CityWide(Officers.Statistics)));
        Assert.Equal("0", ClickHouseReportStore.Scope(DataScopeContext.None));
        Assert.Equal("0", ClickHouseReportStore.Scope(DataScopeContext.Public));
    }

    [Fact]
    public void Article55_has_exactly_four_conditions()
    {
        Assert.Equal(["has_certificate", "no_dispute", "no_seizure", "within_term"], ClickHouseReportStore.Article55Conditions);
    }
}

public sealed class CdcLakeFormatTests
{
    private static CdcMessage Message(string topic, int partition, long offset, string? value) =>
        new(topic, partition, offset, new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero), Encoding.UTF8.GetBytes("{\"id\":\"x\"}"), value is null ? null : Encoding.UTF8.GetBytes(value));

    [Fact]
    public void Object_key_names_topic_day_partition_and_offsets()
    {
        var key = CdcLakeFormat.ObjectKey([Message("gddd.shared.transaction_case", 2, 5, "{}"), Message("gddd.shared.transaction_case", 2, 9, "{}")]);
        Assert.Equal("cdc/gddd.shared.transaction_case/2026/12/01/p2-o00000000000000000005-00000000000000000009.ndjson", key);
    }

    [Fact]
    public void Object_key_rejects_unsafe_topic()
    {
        Assert.Throws<ArgumentException>(() => CdcLakeFormat.ObjectKey([Message("../etc", 0, 0, "{}")]));
    }

    [Fact]
    public void Lines_keep_debezium_json_and_tombstones_are_null()
    {
        var bytes = CdcLakeFormat.Serialize([Message("gddd.transaction.fee_item", 0, 1, "{\"payload\":{\"op\":\"c\"}}"), Message("gddd.transaction.fee_item", 0, 2, null)]);
        var lines = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        var first = JsonNode.Parse(lines[0])!;
        Assert.Equal("c", first["value"]!["payload"]!["op"]!.GetValue<string>());
        Assert.Equal("2026-12-01 23:30:00.000", first["kafka_ts"]!.GetValue<string>());
        Assert.Equal(JsonValueKind.Null, JsonNode.Parse(lines[1])!["value"]?.GetValueKind() ?? JsonValueKind.Null);
    }

    [Fact]
    public void Segments_split_by_topic_and_partition_in_offset_order()
    {
        var segments = CdcLakeFormat.Segments([
            Message("gddd.a.b", 0, 3, "{}"), Message("gddd.a.b", 1, 1, "{}"), Message("gddd.a.b", 0, 2, "{}"),
        ]).ToList();
        Assert.Equal(2, segments.Count);
        Assert.Equal([2L, 3L], segments.Single(s => s[0].Partition == 0).Select(m => m.Offset));
    }

    [Theory]
    [InlineData("gddd.shared.transaction_case", true)]
    [InlineData("gddd.identity.registry_branch_coverage", true)]
    [InlineData("gddd.domain.case_state_changed", false)]
    public void Default_topic_pattern_covers_cdc_topics_only(string topic, bool expected)
    {
        Assert.Equal(expected, System.Text.RegularExpressions.Regex.IsMatch(topic, CdcLakeFormat.DefaultTopicPattern));
    }
}

public sealed class GrpcHelperTests
{
    [Theory]
    [InlineData("500", true, 500)]
    [InlineData("\"750\"", true, 750)]
    [InlineData("true", false, 0)]
    [InlineData("khong-phai-json", false, 0)]
    public void Setting_values_parse_as_integers(string json, bool ok, int expected)
    {
        Assert.Equal(ok, GrpcSystemSettings.TryParseInt(json, out var value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void Signed_object_excludes_signature_block_and_carries_digest()
    {
        var body = new JsonObject { ["notes"] = "Ghi chú", ["signature"] = new JsonObject { ["signature_id"] = "s" } };
        var action = SignedAction.FromIfMatch("periodic_report.finalize", "periodic_report", Guid.Empty.ToString("D"), "\"3\"", body);
        var request = GrpcSignatureVerifier.BuildRequest(new SignatureBlock("s", "c"), Officers.Leader, action);
        Assert.DoesNotContain("signature", request.SignedObject.BodyJson, StringComparison.Ordinal);
        Assert.Equal("3", request.SignedObject.TargetVersion);
        Assert.Equal(action.Digest(), request.SignedDigest.ToByteArray());
    }
}
