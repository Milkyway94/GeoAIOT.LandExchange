using Gddd.Document.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gddd.Document.Tests;

/// <summary>
/// Signatures:CitizenCertificateIdentity (docs/04 QT-SIG6 bước c, task T2.C12): giá trị khác <c>required</c>,
/// <c>when_present</c> thì service không khởi động (đăng ký dịch vụ lỗi trước khi dựng host). CẦN CHỐT: CC-189.
/// </summary>
public sealed class CitizenCertificateIdentityStartupTests
{
    private static IConfiguration Configuration(string? mode)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Document"] = "Host=khong-dung;Database=gia_lap",
        };
        if (mode is not null)
        {
            values["Signatures:CitizenCertificateIdentity"] = mode;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("required")]
    [InlineData("when_present")]
    public void Contract_values_register(string? mode) =>
        new ServiceCollection().AddDocumentService(Configuration(mode));

    [Theory]
    [InlineData("off")]
    [InlineData("REQUIRED")]
    [InlineData("not_checked_cc189")]
    public void Other_value_fails_startup(string mode)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddDocumentService(Configuration(mode)));
        Assert.Contains("Signatures:CitizenCertificateIdentity", ex.Message, StringComparison.Ordinal);
    }
}
