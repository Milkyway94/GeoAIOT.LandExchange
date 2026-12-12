using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Đọc phần mở rộng chứng thư, thời gian ASN.1 và kiểm chữ ký của phản hồi OCSP, CRL.</summary>
internal static class Asn1Support
{
    public const string OidAuthorityInfoAccess = "1.3.6.1.5.5.7.1.1";
    public const string OidOcspAccessMethod = "1.3.6.1.5.5.7.48.1";
    public const string OidCrlDistributionPoints = "2.5.29.31";
    public const string OidOcspSigning = "1.3.6.1.5.5.7.3.9";
    public const string OidSha256 = "2.16.840.1.101.3.4.2.1";

    private static readonly Asn1Tag UriTag = new(TagClass.ContextSpecific, 6);

    /// <summary>Địa chỉ OCSP trong Authority Information Access.</summary>
    public static IReadOnlyList<Uri> OcspUrls(X509Certificate2 certificate)
    {
        var extension = certificate.Extensions[OidAuthorityInfoAccess];
        if (extension is null)
        {
            return [];
        }

        var urls = new List<Uri>();
        var reader = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
        while (reader.HasData)
        {
            var description = reader.ReadSequence();
            var method = description.ReadObjectIdentifier();
            if (description.PeekTag().HasSameClassAndValue(UriTag) && method == OidOcspAccessMethod)
            {
                AddHttp(urls, description.ReadCharacterString(UniversalTagNumber.IA5String, UriTag));
            }
        }

        return urls;
    }

    /// <summary>Địa chỉ CRL trong CRL Distribution Points (mọi uniformResourceIdentifier).</summary>
    public static IReadOnlyList<Uri> CrlUrls(X509Certificate2 certificate)
    {
        var extension = certificate.Extensions[OidCrlDistributionPoints];
        if (extension is null)
        {
            return [];
        }

        var urls = new List<Uri>();
        CollectUris(new AsnReader(extension.RawData, AsnEncodingRules.DER), urls);
        return urls;
    }

    private static void CollectUris(AsnReader reader, List<Uri> urls)
    {
        while (reader.HasData)
        {
            var tag = reader.PeekTag();
            if (tag.HasSameClassAndValue(UriTag) && !tag.IsConstructed)
            {
                AddHttp(urls, reader.ReadCharacterString(UniversalTagNumber.IA5String, UriTag));
            }
            else if (tag.IsConstructed)
            {
                CollectUris(reader.ReadSequence(tag), urls);
            }
            else
            {
                reader.ReadEncodedValue();
            }
        }
    }

    // Chỉ http(s): chuỗi đã tới gốc tin cậy nên địa chỉ do CA tin cậy ghi; không theo scheme khác.
    private static void AddHttp(List<Uri> urls, string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            urls.Add(uri);
        }
    }

    /// <summary>Đọc UTCTime hoặc GeneralizedTime.</summary>
    public static DateTimeOffset ReadTime(AsnReader reader) =>
        reader.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) ? reader.ReadUtcTime() : reader.ReadGeneralizedTime();

    /// <summary>Có phần tử thời gian ở đầu không (trường tuỳ chọn nextUpdate của CRL).</summary>
    public static bool NextIsTime(AsnReader reader) =>
        reader.HasData && (reader.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) || reader.PeekTag().HasSameClassAndValue(Asn1Tag.GeneralizedTime));

    /// <summary>Số serial của chứng thư dạng số nguyên không dấu.</summary>
    public static BigInteger Serial(X509Certificate2 certificate) =>
        new(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true);

    /// <summary>Kiểm chữ ký <paramref name="signature"/> trên <paramref name="data"/> bằng khoá công khai của <paramref name="signer"/>.</summary>
    public static bool VerifySignature(X509Certificate2 signer, string algorithmOid, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        var hash = algorithmOid switch
        {
            "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
            // SHA-1 và thuật toán khác: không nhận (docs/05 mục 5.17: không dùng SHA-1).
            _ => default,
        };
        if (hash == default)
        {
            return false;
        }

        if (algorithmOid.StartsWith("1.2.840.113549", StringComparison.Ordinal))
        {
            using var rsa = signer.GetRSAPublicKey();
            return rsa is not null && rsa.VerifyData(data, signature, hash, RSASignaturePadding.Pkcs1);
        }

        using var ecdsa = signer.GetECDsaPublicKey();
        return ecdsa is not null && ecdsa.VerifyData(data, signature, hash, DSASignatureFormat.Rfc3279DerSequence);
    }

    /// <summary>Đọc AlgorithmIdentifier, trả OID.</summary>
    public static string ReadAlgorithm(AsnReader reader)
    {
        var algorithm = reader.ReadSequence();
        return algorithm.ReadObjectIdentifier();
    }
}
