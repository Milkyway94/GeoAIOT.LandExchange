using Gddd.DataMasking;
using System.Text.Json.Nodes;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Task T4.5: kiểm giá trị cấu hình, quy tắc khiếu nại, mẫu che số định danh trong nội dung chuyển khoản.</summary>
public sealed class T45UnitTests
{
    private static SystemSetting Setting(string key, string type, decimal? min = null, decimal? max = null) =>
        new() { Key = key, ValueType = type, GroupCode = "sla", Name = key, MinValue = min, MaxValue = max };

    private static IReadOnlyList<SettingIssue> Check(SystemSetting s, string json) =>
        SettingRules.Validate(s, JsonNode.Parse(json), SettingCommands.MandatoryImmediate);

    [Fact]
    public void Integer_RespectsTypeAndRange()
    {
        var s = Setting("officer_session_idle_minutes", "integer", 5, 120);
        Assert.Empty(Check(s, "30"));
        Assert.Contains(Check(s, "4"), i => i.Issue == "below_min");
        Assert.Contains(Check(s, "121"), i => i.Issue == "above_max");
        Assert.Contains(Check(s, "30.5"), i => i.Issue == "must_be_integer");
        Assert.Contains(Check(s, "\"30\""), i => i.Issue == "must_be_integer");
        Assert.Contains(SettingRules.Validate(s, null, SettingCommands.MandatoryImmediate), i => i.Issue == "required");
    }

    [Fact]
    public void Boolean_And_String_Types()
    {
        Assert.Empty(Check(Setting("auto_rebalance_load", "boolean"), "true"));
        Assert.Contains(Check(Setting("auto_rebalance_load", "boolean"), "1"), i => i.Issue == "must_be_boolean");
        Assert.Contains(Check(Setting("x", "string"), "\"  \""), i => i.Issue == "must_be_string");
    }

    [Fact]
    public void LedgerKeys_AcceptOnlyAnchorNetworkDomain()
    {
        var primary = Setting(SettingRules.LedgerPrimaryKey, "enum");
        Assert.Empty(Check(primary, "\"besu\""));
        // Không có giá trị nào nghĩa là tắt ghi mốc (ràng buộc 6): "none" chỉ hợp lệ cho lớp ghi kép.
        Assert.Contains(Check(primary, "\"none\""), i => i.Issue == "not_in_domain");
        Assert.Contains(Check(primary, "\"off\""), i => i.Issue == "not_in_domain");
        var secondary = Setting(SettingRules.LedgerSecondaryKey, "enum");
        Assert.Empty(Check(secondary, "\"none\""));
        Assert.Empty(Check(secondary, "\"ndachain\""));
        Assert.Contains(Check(Setting("unknown_enum", "enum"), "\"besu\""), i => i.Issue == "not_in_domain");
    }

    [Fact]
    public void AnchorImmediate_CannotDropMandatoryTypes()
    {
        var s = Setting(SettingRules.AnchorImmediateKey, "array");
        Assert.Empty(Check(s, """["case_approval","case_rejection","legal_data_change","restriction_add","privacy_request_decision"]"""));
        Assert.Contains(Check(s, """["case_approval","case_rejection","legal_data_change"]"""), i => i.Issue == "mandatory_immediate_removed");
        Assert.Contains(Check(s, "[]"), i => i.Issue == "mandatory_immediate_removed");
        Assert.Contains(Check(s, """["case_approval","case_rejection","legal_data_change","restriction_add"]"""), i => i.Issue == "mandatory_immediate_removed");
        Assert.Contains(Check(s, """["case_approval","case_rejection","legal_data_change","restriction_add","privacy_request_decision","config_change"]"""), i => i.Field == "value[5]" && i.Issue == "not_in_domain");
    }

    [Fact]
    public void ArrayKeys_ValidateElements()
    {
        Assert.Empty(Check(Setting("officer_ip_allowlist", "array"), """["10.0.0.0/8","192.168.1.0/24"]"""));
        Assert.Contains(Check(Setting("officer_ip_allowlist", "array"), """["10.0.0.0/33"]"""), i => i.Issue == "invalid_cidr");
        Assert.Contains(Check(Setting("article55_enabled_conditions", "array"), """["not_a_condition"]"""), i => i.Issue == "not_in_domain");
    }

    [Fact]
    public void ObjectKeys_ValidateShape()
    {
        Assert.Empty(Check(Setting("working_calendar", "object"), """{"weekend":[6,7],"holidays":["2027-01-01"]}"""));
        Assert.Contains(Check(Setting("working_calendar", "object"), """{"weekend":[8],"holidays":["01/01/2027"]}"""), i => i.Field == "value.weekend");
        Assert.Empty(Check(Setting("fee_schedule_hdnd", "object"), """{"appraisal_fee_vnd":null,"note":"chưa có nghị quyết"}"""));
        Assert.Contains(Check(Setting("fee_schedule_hdnd", "object"), """{"appraisal_fee_vnd":-1}"""), i => i.Issue == "invalid_amount");
    }

    [Fact]
    public void SameValue_IgnoresFormatting()
    {
        Assert.True(SettingRules.SameValue("{\"a\": 1, \"b\": [1,2]}", JsonNode.Parse("{\"b\":[1,2],\"a\":1}")));
        Assert.False(SettingRules.SameValue("30", JsonNode.Parse("31")));
    }

    [Theory]
    [InlineData("sla", "config.business_rule")]
    [InlineData("automation", "config.automation")]
    [InlineData("land_price", "config.land_price")]
    [InlineData("template", "config.template")]
    [InlineData("unknown", null)]
    public void PermissionFor_Group(string group, string? expected) => Assert.Equal(expected, SettingRules.PermissionFor(group));

    [Fact]
    public void MandatoryImmediate_MatchesLibrarySet()
    {
        // Khớp trigger guard_system_setting của transaction V011.
        Assert.Equal(["case_approval", "case_rejection", "legal_data_change", "privacy_request_decision", "restriction_add"], SettingCommands.MandatoryImmediate.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ComplaintCode_AndReceipt_ShareSequence()
    {
        Assert.Equal("KN-2026-00113", ComplaintRules.Code(ComplaintType.Appeal, 2026, 113));
        Assert.Equal("PA-2026-00001", ComplaintRules.Code(ComplaintType.Feedback, 2026, 1));
        Assert.Equal("TC-2027-99999", ComplaintRules.Code(ComplaintType.Denunciation, 2027, 99_999));
        Assert.Equal("BN-2026-00113", ComplaintRules.ReceiptNo(2026, 113));
        Assert.Equal(113, ComplaintRules.SequenceOf("KN-2026-00113"));
        Assert.Null(ComplaintRules.SequenceOf("XX-2026-00113"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ComplaintRules.Code(ComplaintType.Appeal, 2026, 100_000));
    }

    [Fact]
    public void DueAt_CalendarDays_EndOfDayVietnam()
    {
        // docs/04 mục 3.11: gửi 08/12/2026 16:10, khiếu nại 30 ngày, hạn 07/01/2027 23:59:59 +07:00.
        var zone = Gddd.Time.VietnamTime.Zone;
        var submitted = new DateTimeOffset(2026, 12, 8, 16, 10, 0, TimeSpan.FromHours(7));
        Assert.Equal(new DateTimeOffset(2027, 1, 7, 23, 59, 59, TimeSpan.FromHours(7)), ComplaintRules.EndOfDayAfter(submitted, 30, zone));
        // Gửi lúc 23:30 UTC = 06:30 hôm sau giờ Việt Nam: ngày gửi tính theo giờ Việt Nam.
        var lateUtc = new DateTimeOffset(2026, 12, 8, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.FromHours(7)), ComplaintRules.EndOfDayAfter(lateUtc, 15, zone));
        Assert.Equal("complaint_feedback_days", ComplaintRules.DueDaysKey(ComplaintType.Feedback));
        Assert.Equal(15, ComplaintRules.DefaultDueDays(ComplaintType.Feedback));
        Assert.Equal(30, ComplaintRules.DefaultDueDays(ComplaintType.Denunciation));
    }

    [Theory]
    [InlineData("0920•••••417", "0920•••••417")]
    [InlineData("092012345417", "0920•••••417")]
    [InlineData("0920*****417", "0920•••••417")]
    [InlineData("0920xxxxx417", "0920•••••417")]
    [InlineData("0920 ••••• 417", "0920•••••417")]
    [InlineData("0920.....417", null)]
    [InlineData("09••••417", null)]
    [InlineData("0920•••5•417", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeMaskedNationalId_ToSharedPattern(string? input, string? expected) =>
        Assert.Equal(expected, Masking.NormalizeMaskedNationalId(input));

    [Theory]
    [InlineData("0920*****417", "CT-NK-025-148 0920•••••417")]
    [InlineData("092012345417", "CT-NK-025-148 0920•••••417")]
    [InlineData("không đọc được", "CT-NK-025-148")]
    public void TransferMemo_UsesSharedMask_ForEveryMethod(string masked, string expected) =>
        Assert.Equal(expected, PaymentCodes.TransferMemo("CT-NK-025-148", masked));
}
