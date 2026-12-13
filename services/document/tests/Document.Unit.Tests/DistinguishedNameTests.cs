using System.Security.Cryptography.X509Certificates;
using Gddd.Document.Domain;

namespace Gddd.Document.Tests;

/// <summary>So tổ chức cấp bền với cách in chuỗi khác nhau (Go RFC 4514 ","; .NET ", "), task T2.5g.</summary>
public sealed class DistinguishedNameTests
{
    private const string Go = "CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN";

    [Theory]
    [InlineData("CN=CA GIẢ LẬP - CẤP 2, O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP, C=VN")]
    [InlineData("CN=ca giả lập - cấp 2;O=Tổ chức chứng thực giả lập;C=vn")]
    [InlineData("cn=CA  GIẢ LẬP - CẤP 2 , o=TỔ CHỨC CHỨNG THỰC GIẢ LẬP ,c=VN")]
    [InlineData("OID.2.5.4.3=CA GIẢ LẬP - CẤP 2, 2.5.4.10=TỔ CHỨC CHỨNG THỰC GIẢ LẬP, C=VN")]
    [InlineData("CN=\"CA GIẢ LẬP - CẤP 2\", O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP, C=VN")]
    public void Same_name_in_other_spellings_is_equivalent(string other) =>
        Assert.True(DistinguishedName.Equivalent(Go, other));

    [Theory]
    [InlineData("CN=CA GIẢ LẬP - CẤP 3,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN")]
    [InlineData("O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,CN=CA GIẢ LẬP - CẤP 2,C=VN")]
    [InlineData("CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP")]
    [InlineData("không phải DN")]
    [InlineData("")]
    public void Different_or_unreadable_names_are_not_equivalent(string other) =>
        Assert.False(DistinguishedName.Equivalent(Go, other));

    [Fact]
    public void Certificate_name_canonical_form_matches_go_and_dotnet_strings()
    {
        var name = new X500DistinguishedName("CN=CA GIẢ LẬP - CẤP 2, O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP, C=VN");

        Assert.Equal(Go, DistinguishedName.Canonical(name));
        Assert.True(DistinguishedName.Matches(Go, name));
        Assert.True(DistinguishedName.Matches(name.Name, name));
        Assert.False(DistinguishedName.Matches("CN=CA KHAC,C=VN", name));
    }

    [Fact]
    public void Escaped_commas_and_unknown_attributes_round_trip()
    {
        // Giá trị có dấu phẩy: Go thoát "\,", .NET đặt trong nháy kép.
        using var pki = new TestPki("\"CA, PHONG KIEM THU\"");
        using var cert = pki.Issue("CONG DAN, OID.0.9.2342.19200300.100.1.1=CCCD:001099000123");

        Assert.Equal("CN=CA\\, PHONG KIEM THU", DistinguishedName.Canonical(cert.IssuerName));
        Assert.True(DistinguishedName.Matches(cert.IssuerName.Name, cert.IssuerName), cert.IssuerName.Name);
        Assert.True(DistinguishedName.Matches("CN=CA\\, PHONG KIEM THU", cert.IssuerName));

        // UID: .NET in "userId=giá trị", Go in "x=#<DER hex>"; cả hai cùng chỉ chủ thể.
        var uid = cert.SubjectName.EnumerateRelativeDistinguishedNames().Single(r => r.GetSingleElementType().Value == "0.9.2342.19200300.100.1.1");
        var set = new System.Formats.Asn1.AsnReader(uid.RawData, System.Formats.Asn1.AsnEncodingRules.DER).ReadSetOf();
        var pair = set.ReadSequence();
        pair.ReadObjectIdentifier();
        var der = Convert.ToHexStringLower(pair.ReadEncodedValue().Span);
        var diag = cert.SubjectName.Name + " | " + DistinguishedName.Canonical(cert.SubjectName) + " | " + der;
        Assert.True(DistinguishedName.Matches(cert.SubjectName.Name, cert.SubjectName), diag);
        Assert.True(DistinguishedName.Matches("CN=CONG DAN,0.9.2342.19200300.100.1.1=#" + der, cert.SubjectName), diag);
        Assert.True(DistinguishedName.Matches("CN=CONG DAN,UID=CCCD:001099000123", cert.SubjectName), diag);
        Assert.False(DistinguishedName.Matches("CN=CONG DAN,UID=CCCD:001099000999", cert.SubjectName));
    }
}
