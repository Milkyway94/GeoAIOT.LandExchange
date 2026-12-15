using Identity.Application;

namespace Identity.Unit.Tests;

/// <summary>Task T4.16: danh sách redirect_uri cổng web và ứng dụng, so khớp tuyệt đối từng phần tử (QT-VR2, QT-VR7).</summary>
public sealed class RedirectUriPolicyTests
{
    private static readonly CitizenLoginPolicy Policy = new()
    {
        AllowedRedirectUris = [new Uri("https://cong-cong-dan.test/dang-nhap/xu-ly"), new Uri("sangddcantho://dang-nhap/xu-ly")],
    };

    [Theory]
    [InlineData("https://cong-cong-dan.test/dang-nhap/xu-ly", true)]
    [InlineData("sangddcantho://dang-nhap/xu-ly", true)]
    [InlineData("sangddcantho://dang-nhap/xu-ly#x", false)]
    [InlineData("https://cong-cong-dan.test/dang-nhap/xu-ly#a", false)]
    [InlineData("https://cong-cong-dan.test/dang-nhap/xu-ly?next=/", false)]
    [InlineData("sangddcantho://dang-nhap/khac", false)]
    [InlineData("https://cong-cong-dan.test/dang-nhap/xu-ly/them", false)]
    [InlineData("https://lua-dao.test/dang-nhap/xu-ly", false)]
    public void ExactMatchOnly(string uri, bool allowed) =>
        Assert.Equal(allowed, Policy.IsAllowed(new Uri(uri)));

    [Fact]
    public void RelativeOrNull_NotAllowed()
    {
        Assert.False(Policy.IsAllowed(null));
        Assert.False(Policy.IsAllowed(new Uri("/dang-nhap/xu-ly", UriKind.Relative)));
    }
}
