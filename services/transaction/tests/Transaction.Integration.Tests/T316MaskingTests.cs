namespace Transaction.Integration.Tests;

/// <summary>Task T3.16 (G-14): bên nhận khai số định danh thì hồ sơ chỉ lưu và trả dạng che 0920•••••001.</summary>
public sealed class T316MaskingTests(ServiceFixture fixture)
{
    [Fact]
    public async Task Draft_PartyNationalId_IsMaskedWithDots()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture, transfereeNationalId: "092000000001");

        var detail = await Api.GetAsync(fixture.Citizen(citizen), "/api/v1/cases/" + id);

        Assert.True(detail.Status == 200, detail.Body);
        var transferee = detail.Data["parties"]!.AsArray().Single(p => p!["role"]!.GetValue<string>() == "transferee")!;
        Assert.Equal("0920•••••001", transferee["national_id_masked"]!.GetValue<string>());
    }
}
