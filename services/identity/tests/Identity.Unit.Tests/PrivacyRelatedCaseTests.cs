using Identity.Application;

namespace Identity.Unit.Tests;

/// <summary>Hồ sơ liên quan của yêu cầu chủ thể dữ liệu (QT-PR14, task T4.9). Dữ liệu giả lập.</summary>
public sealed class PrivacyRelatedCaseTests
{
    private static readonly Guid Citizen = Guid.Parse("0193b7c2-0000-7000-8000-00000000c001");
    private static readonly Guid Other = Guid.Parse("0193b7c2-0000-7000-8000-00000000c002");

    [Fact]
    public void Involves_CreatorOrParty_Only()
    {
        var caseId = Guid.CreateVersion7();
        Assert.True(new CaseReference(caseId, "CT-TA-012-033", Citizen, []).Involves(Citizen));
        Assert.True(new CaseReference(caseId, "CT-TA-012-033", Other, [Citizen]).Involves(Citizen));
        Assert.False(new CaseReference(caseId, "CT-TA-012-033", Other, [Other]).Involves(Citizen));
        Assert.False(new CaseReference(caseId, "CT-TA-012-033", null, []).Involves(Citizen));
    }
}

/// <summary>anchor_immediate đọc từ system_setting (QT-PR12) và mẫu che chung (docs/09 mục 9.4).</summary>
public sealed class PrivacyAnchorAndMaskTests
{
    [Fact]
    public void AnchorImmediate_ParsesKnownTypes_IgnoresUnknownAndMalformed()
    {
        var types = CachedSystemSettings.ParseLedgerTypes("""["case_approval","privacy_request_decision","khong_co"]""");
        Assert.Equal(2, types.Count);
        Assert.Contains(Gddd.Outbox.LedgerRecordType.PrivacyRequestDecision, types);
        Assert.Empty(CachedSystemSettings.ParseLedgerTypes("{"));
        Assert.Empty(CachedSystemSettings.ParseLedgerTypes("\"privacy_request_decision\""));
        Assert.Empty(CachedSystemSettings.ParseLedgerTypes(null));
    }

    [Theory]
    [InlineData("092012345417", "0920•••••417")]
    [InlineData("1801234567", "1801•••567")]
    [InlineData("1234567", "•••••••")]
    public void Masks_KeepFourHeadThreeTail(string value, string expected)
    {
        var masked = value.Length == 10 ? Identity.Domain.Masking.TaxCode(value) : Identity.Domain.Masking.NationalId(value);
        Assert.Equal(expected, masked);
    }
}
