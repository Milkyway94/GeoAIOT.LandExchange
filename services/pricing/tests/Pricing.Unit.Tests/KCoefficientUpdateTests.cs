using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Pricing.Application;
using Gddd.Pricing.Application.Commands;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Domain;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Kiểm cập nhật hệ số K, xuất bảng giá và các quy tắc không bịa số. Dữ liệu giả lập.</summary>
public sealed class KCoefficientUpdateTests
{
    [Fact]
    public void Update_validates_value_and_increments_version()
    {
        var k = KCoefficient.Create("ODT", "99001", 1.2m, new DateOnly(2026, 1, 1), "cũ");
        k.Update(1.15m, new DateOnly(2026, 2, 1), new DateOnly(2027, 1, 1), "mới");
        Assert.Equal(1.15m, k.Coefficient);
        Assert.Equal(new DateOnly(2026, 2, 1), k.ValidFrom);
        Assert.Equal(new DateOnly(2027, 1, 1), k.ValidTo);
        Assert.Equal("mới", k.LegalBasis);
        Assert.Equal(2, k.Version);

        var ex = Assert.Throws<PricingRuleException>(() => k.Update(1m, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 1), null));
        Assert.Equal("invalid_validity", ex.Issue);
        Assert.Throws<PricingRuleException>(() => k.Update(0m, new DateOnly(2026, 2, 1), null, null));
    }

    [Fact]
    public void Validator_reports_unknown_and_invalid_fields()
    {
        var valid = KCoefficientUpdateValidator.Parse(new JsonObject
        {
            ["coefficient"] = 1.25m,
            ["valid_to"] = null,
            ["legal_basis"] = "  Căn cứ mới  ",
        });
        Assert.Equal(1.25m, valid.Coefficient);
        Assert.Null(valid.ValidFrom);
        Assert.True(valid.ValidToSpecified);
        Assert.Null(valid.ValidTo);
        Assert.True(valid.LegalBasisSpecified);
        Assert.Equal("Căn cứ mới", valid.LegalBasis);

        var ex = Assert.Throws<GdddException>(() => KCoefficientUpdateValidator.Parse(new JsonObject
        {
            ["coefficient"] = "1.2",
            ["valid_from"] = "2026-13-01",
            ["valid_to"] = "2026-02-01",
            ["legal_basis"] = 5,
            ["land_type_code"] = "ODT",
        }));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        var issues = ex.Details!.Select(d => d.Field + ":" + d.Issue).ToList();
        Assert.Contains("coefficient:invalid_value", issues);
        Assert.Contains("valid_from:invalid_date", issues);
        Assert.Contains("legal_basis:invalid_value", issues);
        Assert.Contains("land_type_code:unknown_field", issues);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("007", false)]
    [InlineData("\"3\"", true)]
    [InlineData("W/\"3\"", true)]
    [InlineData("3", true)]
    public void If_match_parses_version(string? header, bool ok)
    {
        Assert.Equal(ok, UpdateKCoefficientHandler.TryParseVersion(header, out _));
    }

    [Fact]
    public async Task Handler_requires_if_match_and_forwards_expected_version()
    {
        var writer = new CapturingWriter();
        var handler = new UpdateKCoefficientHandler(writer);
        var update = new KCoefficientUpdate(1.3m, null, null, false, null, false);
        var actor = new ActorContext(Guid.CreateVersion7(), "system_admin", "req-1", null, null, null);

        var ex = await Assert.ThrowsAsync<GdddException>(() => handler.HandleAsync(Guid.CreateVersion7(), null, update, actor, TestContext.Current.CancellationToken));
        Assert.Equal("If-Match", Assert.Single(ex.Details!).Field);

        await handler.HandleAsync(Guid.CreateVersion7(), "W/\"7\"", update, actor, TestContext.Current.CancellationToken);
        Assert.Equal(7, writer.ExpectedVersion);
    }

    [Fact]
    public async Task Export_builds_xlsx_with_current_period_rows_and_k_blank_when_missing()
    {
        var now = new DateTimeOffset(2026, 6, 1, 3, 0, 0, TimeSpan.Zero);
        var store = new InMemoryPricingStore();
        var periodId = Guid.CreateVersion7();
        var z1 = LandPriceZone.Create(periodId, "Z-01", "Vùng Một", "99001", "Đường Một", null);
        var z2 = LandPriceZone.Create(periodId, "Z-02", "Vùng Hai", "99001", null, null);
        store.Zones.AddRange([z1, z2]);
        store.Rows.Add(LandPriceTableRow.Create(periodId, "Bảng giá giả lập 2026", z1.Id, "ODT", LandPricePosition.Position1, "Mặt tiền", Gddd.Time.MoneyVnd.FromDong(5_000_000), new DateOnly(2026, 1, 1), "Căn cứ"));
        store.Rows.Add(LandPriceTableRow.Create(periodId, "Bảng giá giả lập 2026", z2.Id, "CLN", LandPricePosition.Position2, null, Gddd.Time.MoneyVnd.FromDong(300_000), new DateOnly(2026, 1, 1), "Căn cứ"));
        store.Ks.Add(KCoefficient.Create("ODT", null, 1.2m, new DateOnly(2026, 1, 1), "K"));

        var handler = new ExportLandPricesHandler(store, new PricingOptions(), new FixedTime(now));
        var file = await handler.HandleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("bang-gia-dat.xlsx", file.FileName);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(file.Content), System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Tên kỳ", xml);
        Assert.Contains("Bảng giá giả lập 2026", xml);
        Assert.Contains("Z-01", xml);
        Assert.Contains("5000000", xml);
        Assert.Contains("1.2000", xml);
        Assert.Contains("6000000", xml);
        Assert.Contains("Z-02", xml);
        Assert.Contains("300000", xml);
    }

    [Fact]
    public async Task Export_without_effective_period_is_not_found()
    {
        var handler = new ExportLandPricesHandler(new InMemoryPricingStore(), new PricingOptions(), new FixedTime(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        var ex = await Assert.ThrowsAsync<GdddException>(() => handler.HandleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
        Assert.Equal("no_effective_period", Assert.Single(ex.Details!).Issue);
    }

    private sealed class CapturingWriter : IKCoefficientWriter
    {
        public int? ExpectedVersion { get; private set; }

        public Task<KCoefficient> UpdateAsync(Guid id, int expectedVersion, KCoefficientUpdate update, ActorContext actor, CancellationToken cancellationToken)
        {
            ExpectedVersion = expectedVersion;
            return Task.FromResult(KCoefficient.Create("ODT", null, update.Coefficient, new DateOnly(2026, 1, 1), null));
        }
    }
}
