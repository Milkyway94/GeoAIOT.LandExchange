using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;
using Bc = Gddd.Blockchain.V1;

namespace Transaction.Unit.Tests;

/// <summary>Task T3.14 (V3 L1, L3, G-09, G-17): phần logic thuần. Dữ liệu giả lập.</summary>
public sealed class T314UnitTests
{
    // ---------------- L3 ----------------

    [Fact]
    public void NoticeLine_ZeroWithoutReason_IsWaivedWithDefaultReason()
    {
        var (status, reason) = CaseStepCommands.NoticeLineStatus(new TaxNoticeLine(FeeType.PersonalIncomeTax, FeePayerRole.Heir, 0, null, null), "TB-GL-1");
        Assert.Equal(FeeStatus.Waived, status);
        Assert.Equal("Số phải nộp 0 đồng theo thông báo của cơ quan thuế số TB-GL-1", reason);
    }

    [Fact]
    public void NoticeLine_WithReason_UsesNoticeReason_EvenWhenZero()
    {
        var (status, reason) = CaseStepCommands.NoticeLineStatus(new TaxNoticeLine(FeeType.RegistrationFee, FeePayerRole.Heir, 0, null, null, "Miễn giữa cha mẹ và con (giả lập)"), "TB-GL-1");
        Assert.Equal(FeeStatus.Waived, status);
        Assert.Equal("Miễn giữa cha mẹ và con (giả lập)", reason);
    }

    [Fact]
    public void NoticeLine_Positive_IsUnpaid_BlankReasonIgnored()
    {
        Assert.Equal((FeeStatus.Unpaid, (string?)null),
            CaseStepCommands.NoticeLineStatus(new TaxNoticeLine(FeeType.RegistrationFee, FeePayerRole.Transferee, 5_000_000, null, null, "   "), "TB-GL-1"));
    }

    // ---------------- L1 ----------------

    [Fact]
    public void FinanceOptions_Missing_AreReported_WithCanChotCodes()
    {
        var missing = new FinanceOptions().MissingSettings();
        Assert.Equal(4, missing.Count);
        Assert.Contains(missing, m => m.StartsWith("Finance:TreasuryName", StringComparison.Ordinal));
        Assert.Contains(missing, m => m.StartsWith("Finance:RevenueAccount", StringComparison.Ordinal) && m.Contains("CC-15", StringComparison.Ordinal));
        Assert.Contains(missing, m => m.StartsWith("Finance:HoldingAccount", StringComparison.Ordinal));
        Assert.Contains(missing, m => m.StartsWith("Finance:OnlineOrderLifetime", StringComparison.Ordinal) && m.Contains("T3.2-ORDER-EXPIRY", StringComparison.Ordinal));
        Assert.Empty(new FinanceOptions { RevenueAccount = "GL-1", HoldingAccount = "GL-2", TreasuryName = "Kho bạc giả lập", OnlineOrderLifetime = TimeSpan.FromHours(1) }.MissingSettings());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    public void FinanceOptions_NonPositiveLifetime_FailsFast(int seconds) =>
        Assert.Throws<InvalidOperationException>(() => new FinanceOptions { OnlineOrderLifetime = TimeSpan.FromSeconds(seconds) }.MissingSettings());

    // ---------------- G-09 ----------------

    [Fact]
    public void AnchorRef_NoInfo_OrNoBatch_IsPendingForm_WithoutId()
    {
        foreach (var info in new AnchorStatusInfo?[] { null, new("confirmed", "GL-MA", DateTimeOffset.UtcNow) })
        {
            var node = AnchorViews.AnchorRef(info);
            Assert.Equal("pending", node["status"]!.GetValue<string>());
            Assert.Equal("immediate", node["anchor_mode"]!.GetValue<string>());
            Assert.False(node.ContainsKey("id"));
            Assert.False(node.ContainsKey("merkle_root"));
            Assert.False(node.ContainsKey("network"));
        }
    }

    [Fact]
    public void AnchorRef_PrefersConfirmedPrimary_IgnoresSecondary()
    {
        var now = DateTimeOffset.UtcNow;
        var primary = Layer("primary", "confirmed", now);
        var info = new AnchorStatusInfo("confirmed", null, now)
        {
            Anchors = [Layer("secondary", "confirmed", now.AddMinutes(1)), Layer("primary", "submitted", now.AddMinutes(2)), primary],
        };
        var node = AnchorViews.AnchorRef(info);
        Assert.Equal(primary.Id.ToString("D"), node["id"]!.GetValue<string>());
        Assert.Equal("confirmed", node["status"]!.GetValue<string>());
        Assert.Equal("local_hash_chain", node["network"]!.GetValue<string>());
        Assert.Equal(primary.MerkleRootHex, node["merkle_root"]!.GetValue<string>());
    }

    [Fact]
    public void AnchorRef_ConfirmedPrimaryWithoutMerkleRoot_IsPendingForm_QtAp7()
    {
        var now = DateTimeOffset.UtcNow;
        var info = new AnchorStatusInfo("confirmed", null, now) { Anchors = [Layer("primary", "confirmed", now) with { MerkleRootHex = null }] };
        var node = AnchorViews.AnchorRef(info);
        Assert.Equal("pending", node["status"]!.GetValue<string>());
        Assert.False(node.ContainsKey("id"));
    }

    [Fact]
    public void LedgerAnchor_Mapping_HexRoot_OptionalFieldsNull_BadIdDropped()
    {
        var a = new Bc.LedgerAnchor
        {
            AnchorId = Guid.NewGuid().ToString("D"),
            AnchorGroupId = Guid.NewGuid().ToString("D"),
            AnchorMode = Bc.AnchorMode.Immediate,
            Network = Bc.AnchorNetwork.LocalHashChain,
            AnchorRole = Bc.AnchorRole.Primary,
            Status = Bc.AnchorStatus.Confirmed,
            CrossCheckStatus = Bc.AnchorCrossCheckStatus.NotApplicable,
            MerkleRoot = Google.Protobuf.ByteString.CopyFrom(0xAB, 0x01),
            EventCount = 1,
        };
        var layer = GrpcAnchorStatusSource.Layer(a)!;
        Assert.Equal("ab01", layer.MerkleRootHex);
        Assert.Equal("local_hash_chain", layer.Network);
        Assert.Equal("not_applicable", layer.CrossCheckStatus);
        Assert.Null(layer.TxHash);
        Assert.Null(layer.BlockNumber);
        Assert.Null(layer.ChainId);
        a.AnchorId = "khong-phai-uuid";
        Assert.Null(GrpcAnchorStatusSource.Layer(a));
    }

    // ---------------- G-17 ----------------

    [Fact]
    public void AmbiguousCertificateNote_OnlyWhenTwoOrMoreIssued()
    {
        var a = new CertificateInfo(Guid.NewGuid(), "GL-B", "issued", null);
        var b = new CertificateInfo(Guid.NewGuid(), "GL-A", "issued", null);
        var old = new CertificateInfo(Guid.NewGuid(), "GL-C", "replaced", null);
        Assert.Null(CitizenCaseCommands.AmbiguousCertificateNote(Parcel([a, old])));
        var note = CitizenCaseCommands.AmbiguousCertificateNote(Parcel([a, b, old]));
        Assert.NotNull(note);
        Assert.StartsWith("Thửa đất có 2 Giấy chứng nhận đang ở trạng thái đã cấp (GL-A, GL-B)", note, StringComparison.Ordinal);
        Assert.Null(CitizenCaseCommands.CurrentCertificate(Parcel([a, b])));
    }

    private static AnchorLayerInfo Layer(string role, string status, DateTimeOffset at) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "immediate", "local_hash_chain", role, status, "not_applicable", new string('f', 64), 1, null, null, null, at, status == "confirmed" ? at : null, 0);

    private static ParcelInfo Parcel(IReadOnlyList<CertificateInfo> certificates) =>
        new(Guid.NewGuid(), "GL-1", "12", "34", "31117", "Đường Giả Lập", "ODT", 100m, LandUseTermType.Indefinite, null,
            ParcelTradeStatus.Tradable, ParcelSyncStatus.Matched, true, certificates);
}
