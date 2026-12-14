using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>
/// Task T3.11 theo hợp đồng T3.C3: Giấy chứng nhận lúc lập hồ sơ (shared V005), bên nộp khoản trên thông báo thuế
/// (docs/05 5.7a), trường sửa được trên dòng bên (QT-C2a, QT-C9f). Dữ liệu giả lập.
/// </summary>
public sealed class T311UnitTests
{
    private static readonly Guid Creator = Guid.CreateVersion7();

    [Fact]
    public void CurrentCertificate_ExactlyOneIssued_IsRecorded_OtherwiseNull()
    {
        var one = new CertificateInfo(Guid.NewGuid(), "GL-1", "issued", new DateOnly(2015, 5, 2));
        var replaced = new CertificateInfo(Guid.NewGuid(), "GL-0", "replaced", new DateOnly(2010, 1, 1));
        var two = new CertificateInfo(Guid.NewGuid(), "GL-2", "issued", new DateOnly(2020, 1, 1));
        Assert.Equal(one.Id, CitizenCaseCommands.CurrentCertificate(Parcel([replaced, one])));
        Assert.Null(CitizenCaseCommands.CurrentCertificate(Parcel([one, two])));
        Assert.Null(CitizenCaseCommands.CurrentCertificate(Parcel([replaced])));
        Assert.Null(CitizenCaseCommands.CurrentCertificate(Parcel([])));
    }

    [Fact]
    public void NoticePayer_Heir_IsCreatorHeirRow_NotFirstDeclared()
    {
        var c = Case(CaseType.Inheritance);
        var other = Party(CasePartyRole.Heir, null, null, 1);
        var mine = Party(CasePartyRole.Heir, Creator, PartyLinker.CreatorMethod, 2);
        Assert.Same(mine, CaseStepCommands.NoticePayer(c, [other, mine], FeePayerRole.Heir));
        Assert.Null(CaseStepCommands.NoticePayer(c, [other], FeePayerRole.Heir));
    }

    [Fact]
    public void NoticePayer_RoleWithoutParty_IsNull()
    {
        var c = Case(CaseType.Gift);
        var donor = Party(CasePartyRole.Donor, Creator, PartyLinker.CreatorMethod, 1);
        var donee = Party(CasePartyRole.Donee, null, null, 2);
        Assert.Same(donee, CaseStepCommands.NoticePayer(c, [donor, donee], FeePayerRole.Donee));
        Assert.Null(CaseStepCommands.NoticePayer(c, [donor, donee], FeePayerRole.Transferee));
    }

    [Theory]
    [InlineData("share_pct", null)]
    [InlineData("relation_to_subject", null)]
    [InlineData("resides_abroad", null)]
    [InlineData("share_area_m2", null)]
    [InlineData("full_name", "full_name")]
    [InlineData("national_id", "national_id")]
    [InlineData("tax_code", "tax_code")]
    public void ImmutableField_CreatorHeir_OnlyShareRelationAbroad(string sent, string? expected)
    {
        var c = Case(CaseType.Inheritance);
        var row = Party(CasePartyRole.Heir, Creator, PartyLinker.CreatorMethod, 1);
        Assert.Equal(expected, CitizenCaseCommands.ImmutableField(c, row, Input(CasePartyRole.Heir, PartyKind.Citizen, sent)));
    }

    [Fact]
    public void ImmutableField_OrganizationFieldsOnIndividualRow_AreImmutable()
    {
        var c = Case(CaseType.Transfer);
        var row = Party(CasePartyRole.Transferee, null, null, 1);
        Assert.Equal("representative_name", CitizenCaseCommands.ImmutableField(c, row, Input(CasePartyRole.Transferee, PartyKind.Citizen, "representative_name")));
        Assert.Null(CitizenCaseCommands.ImmutableField(c, row, Input(CasePartyRole.Transferee, PartyKind.Citizen, "share_pct")));
        var org = Party(CasePartyRole.Transferee, null, null, 2);
        org.PartyKind = PartyKind.Organization;
        Assert.Null(CitizenCaseCommands.ImmutableField(c, org, Input(CasePartyRole.Transferee, PartyKind.Organization, "tax_code")));
    }

    private static PartyInput Input(CasePartyRole role, PartyKind kind, string sent) =>
        new(role, kind, null, null, null, null, null) { Id = Guid.NewGuid(), Present = new HashSet<string>(["id", "role", "party_kind", sent], StringComparer.Ordinal) };

    private static TransactionCase Case(CaseType type) => new() { Id = Guid.CreateVersion7(), CaseType = type, CreatedByCitizenId = Creator };

    private static CaseParty Party(CasePartyRole role, Guid? citizenId, string? method, int order) => new()
    {
        Id = Guid.CreateVersion7(),
        Role = role,
        PartyKind = PartyKind.Citizen,
        CitizenId = citizenId,
        CitizenLinkMethod = method,
        FullName = "Người Giả Lập",
        CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(order),
    };

    private static ParcelInfo Parcel(IReadOnlyList<CertificateInfo> certificates) =>
        new(Guid.NewGuid(), "GL-1", "12", "34", "31117", "Đường Giả Lập", "ODT", 100m, LandUseTermType.Indefinite, null,
            ParcelTradeStatus.Tradable, ParcelSyncStatus.Matched, true, certificates);
}
