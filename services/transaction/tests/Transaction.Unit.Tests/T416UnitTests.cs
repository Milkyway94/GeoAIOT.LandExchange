using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;
using Bc = Gddd.Blockchain.V1;

namespace Transaction.Unit.Tests;

/// <summary>Task T4.16: return_url (QT-F28), quá thời hiệu khiếu nại (BR-074), trạng thái lớp sổ cái qua gRPC (QT-AL8).</summary>
public sealed class T416UnitTests
{
    private static readonly string[] Prefixes = ["https://dichvucong.gia-lap.invalid/ho-so/", "ung-dung-gia-lap://ho-so/"];

    [Theory]
    [InlineData("https://dichvucong.gia-lap.invalid/ho-so/abc", null)]
    [InlineData("ung-dung-gia-lap://ho-so/thanh-toan", null)]
    [InlineData("https://dichvucong.gia-lap.invalid/khac", "not_allowed")]
    [InlineData("https://lua-dao.invalid/ho-so/", "not_allowed")]
    [InlineData("HTTPS://dichvucong.gia-lap.invalid/ho-so/", "not_allowed")]
    [InlineData("ho-so/tuong-doi", "invalid")]
    [InlineData("https://dichvucong.gia-lap.invalid/ho-so/\u0007", "invalid")]
    public void ReturnUrl_PrefixLengthAndControlChars(string url, string? issue) =>
        Assert.Equal(issue, ReturnUrlPolicy.Check(url, Prefixes));

    [Fact]
    public void ReturnUrl_TooLong_AndEmptyListRejectsAll()
    {
        Assert.Equal("max_length", ReturnUrlPolicy.Check(Prefixes[0] + new string('a', ReturnUrlPolicy.MaxLength), Prefixes));
        Assert.Equal("not_allowed", ReturnUrlPolicy.Check(Prefixes[0], []));
    }

    [Fact]
    public void FiledAfterDeadline_OnlyWhenSubmittedAfterDeadline()
    {
        var deadline = new DateTimeOffset(2026, 12, 1, 23, 59, 59, TimeSpan.FromHours(7));
        Assert.True(ComplaintRules.FiledAfterDeadline(deadline.AddSeconds(1), deadline));
        Assert.False(ComplaintRules.FiledAfterDeadline(deadline, deadline));
        Assert.False(ComplaintRules.FiledAfterDeadline(deadline.AddDays(5), null));
        Assert.False(ComplaintRules.FiledAfterDeadline(null, deadline));
    }

    [Fact]
    public void LedgerStatus_MapsRequestedLayer_UnspecifiedOrMissingIsNull()
    {
        var response = new Bc.GetLedgerStatusResponse { PrimaryNetwork = Bc.AnchorNetwork.LocalHashChain };
        response.Layers.Add(new Bc.LedgerLayerStatus { Network = Bc.AnchorNetwork.Besu, Status = Bc.IntegrationStatus.Healthy, PendingCount = 2 });
        response.Layers.Add(new Bc.LedgerLayerStatus { Network = Bc.AnchorNetwork.Ndachain, Status = Bc.IntegrationStatus.Unspecified });

        Assert.Equal(new LedgerLayerStatus("besu", "healthy", 2), GrpcLedgerStatusSource.Map(response, "besu"));
        Assert.Null(GrpcLedgerStatusSource.Map(response, "ndachain"));
        Assert.Null(GrpcLedgerStatusSource.Map(response, "local_hash_chain"));
    }

    [Fact]
    public void AnchorImmediate_AcceptsThirteenLedgerTypes()
    {
        Assert.Equal(13, SettingRules.LedgerRecordTypes.Count);
        Assert.Contains("setting_change", SettingRules.LedgerRecordTypes);
        Assert.Contains("complaint_response", SettingRules.LedgerRecordTypes);
    }
}
