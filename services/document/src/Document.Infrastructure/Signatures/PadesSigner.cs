using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Tệp PDF không ký được bằng bộ ký tối giản này.</summary>
public sealed class PdfNotSignableException : Exception
{
    /// <summary>Tạo lỗi.</summary>
    public PdfNotSignableException(string message) : base(message)
    {
    }

    /// <summary>Không dùng.</summary>
    public PdfNotSignableException() : base("Tệp PDF không ký được.")
    {
    }

    /// <summary>Không dùng.</summary>
    public PdfNotSignableException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>Kết quả ký PAdES.</summary>
/// <param name="Pdf">Tệp đã ký.</param>
/// <param name="Signer">Chứng thư ký và chuỗi.</param>
/// <param name="Timestamp">Dấu thời gian RFC 3161 đã gắn; null khi không gọi TSA.</param>
/// <param name="TsaCertificate">Chứng thư TSA; null khi không gọi TSA.</param>
public sealed record PadesSignResult(byte[] Pdf, SigningCertificate Signer, Rfc3161TimestampToken? Timestamp, X509Certificate2? TsaCertificate = null);

/// <summary>
/// Ký PAdES (mức B-B: ETSI.CAdES.detached, thuộc tính ESS signing-certificate-v2, không signingTime trong
/// CMS) bằng bản cập nhật tăng dần, không sửa byte nào của tệp gốc. Khoá bí mật nằm ở dịch vụ ký
/// (<see cref="IRemoteSigner"/>): CMS dựng hai lượt, lượt một lấy giá trị băm của thuộc tính đã ký, gửi đi ký,
/// lượt hai gắn chữ ký trả về (thuộc tính đã ký tất định nên hai lượt cho cùng giá trị băm).
/// <para>
/// Giới hạn: chỉ nhận PDF có bảng xref cổ điển (không xref stream) và chưa có AcroForm; chữ ký vô hình,
/// không gắn widget vào trang. Dấu thời gian RFC 3161 (PAdES B-T, docs/09 mục 9.3) gắn khi bên gọi truyền
/// <see cref="ITimestampAuthority"/>.
/// </para>
/// </summary>
public sealed partial class PadesSigner(IRemoteSigner signer)
{
    /// <summary>Số byte dành cho CMS trong /Contents.</summary>
    public const int ContentsCapacity = 16384;

    private const string OidSigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    private const string OidSignatureTimeStamp = "1.2.840.113549.1.9.16.2.14";

    /// <summary>Ký <paramref name="pdf"/> bằng khoá <paramref name="keyId"/> (PAdES B-B, không dấu thời gian).</summary>
    public async Task<byte[]> SignAsync(byte[] pdf, string keyId, string reason, DateTimeOffset signingTime, CancellationToken cancellationToken) =>
        (await SignAsync(pdf, keyId, reason, signingTime, null, cancellationToken)).Pdf;

    /// <summary>
    /// Ký <paramref name="pdf"/> bằng khoá <paramref name="keyId"/>; có <paramref name="tsa"/> thì gắn dấu thời
    /// gian RFC 3161 vào chữ ký (thuộc tính không ký id-aa-signatureTimeStampToken, PAdES B-T).
    /// </summary>
    public async Task<PadesSignResult> SignAsync(
        byte[] pdf, string keyId, string reason, DateTimeOffset signingTime, ITimestampAuthority? tsa, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var signing = await signer.GetCertificateAsync(keyId, cancellationToken);
        var prepared = Prepare(pdf, reason, signingTime);
        var content = prepared.SignedContent();

        byte[] hash;
        using (var capture = new RemoteRsa(signing.Certificate, precomputed: null))
        {
            try
            {
                Encode(content, signing, capture);
                throw new CryptographicException("Không lấy được giá trị băm cần ký.");
            }
            catch (HashCapturedException captured)
            {
                // SignedCms tự kiểm chữ ký vừa tạo bằng khoá công khai, nên lượt một dừng ngay khi có giá trị băm.
                hash = captured.Hash;
            }
        }

        var signature = await signer.SignSha256Async(keyId, hash, cancellationToken);

        using var final = new RemoteRsa(signing.Certificate, (hash, signature));
        var cms = Encode(content, signing, final);
        Rfc3161TimestampToken? token = null;
        X509Certificate2? tsaCertificate = null;
        if (tsa is not null)
        {
            var signed = new SignedCms(new ContentInfo(content), detached: true);
            signed.Decode(cms);
            var signerInfo = signed.SignerInfos[0];
            var stamped = await tsa.TimestampAsync(signerInfo, cancellationToken);
            token = stamped.Token;
            tsaCertificate = stamped.TsaCertificate;
            signerInfo.AddUnsignedAttribute(new AsnEncodedData(OidSignatureTimeStamp, token.AsSignedCms().Encode()));
            // Token không mang chứng thư TSA (certReq = false): gắn vào tập chứng thư của chữ ký để bên kiểm tìm thấy.
            signed.AddCertificate(stamped.TsaCertificate);
            cms = signed.Encode();
        }

        return new PadesSignResult(prepared.Complete(cms), signing, token, tsaCertificate);
    }

    private static byte[] Encode(byte[] content, SigningCertificate signing, RemoteRsa key)
    {
        var cms = new SignedCms(new ContentInfo(content), detached: true);
        var cmsSigner = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, signing.Certificate, key, RSASignaturePadding.Pkcs1)
        {
            DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"),
            IncludeOption = X509IncludeOption.None,
        };
        cmsSigner.Certificates.Add(signing.Certificate);
        cmsSigner.Certificates.AddRange(signing.Chain);
        cmsSigner.SignedAttributes.Add(new AsnEncodedData(OidSigningCertificateV2, SigningCertificateV2(signing.Certificate)));
        cms.ComputeSignature(cmsSigner, silent: true);
        return cms.Encode();
    }

    private static byte[] SigningCertificateV2(X509Certificate2 certificate)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence())
        using (writer.PushSequence())
        {
            // hashAlgorithm mặc định SHA-256 nên bỏ (RFC 5035).
            writer.WriteOctetString(SHA256.HashData(certificate.RawData));
        }

        return writer.Encode();
    }

    /// <summary>Dựng bản cập nhật tăng dần với chỗ giữ /Contents.</summary>
    internal static PreparedPdf Prepare(byte[] pdf, string reason, DateTimeOffset signingTime)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var startXrefIndex = text.LastIndexOf("startxref", StringComparison.Ordinal);
        if (startXrefIndex < 0)
        {
            throw new PdfNotSignableException("Không thấy startxref.");
        }

        var prevMatch = NumberPattern().Match(text, startXrefIndex + "startxref".Length);
        var prev = long.Parse(prevMatch.Groups[1].Value, CultureInfo.InvariantCulture);
        if (prev < 0 || prev >= pdf.Length || !text.AsSpan((int)prev).TrimStart().StartsWith("xref", StringComparison.Ordinal))
        {
            throw new PdfNotSignableException("Chỉ ký được PDF có bảng xref cổ điển.");
        }

        var trailerIndex = text.LastIndexOf("trailer", startXrefIndex, StringComparison.Ordinal);
        if (trailerIndex < 0)
        {
            throw new PdfNotSignableException("Không thấy trailer.");
        }

        var trailer = text[trailerIndex..startXrefIndex];
        var size = int.Parse(Required(SizePattern().Match(trailer)).Groups[1].Value, CultureInfo.InvariantCulture);
        var root = Required(RootPattern().Match(trailer));
        var rootNumber = int.Parse(root.Groups[1].Value, CultureInfo.InvariantCulture);
        var rootGeneration = int.Parse(root.Groups[2].Value, CultureInfo.InvariantCulture);
        var catalog = CatalogDictionary(text, rootNumber, rootGeneration);
        if (catalog.Contains("/AcroForm", StringComparison.Ordinal))
        {
            throw new PdfNotSignableException("PDF đã có AcroForm; bộ ký tối giản chưa hỗ trợ.");
        }

        var sigNumber = size;
        var fieldNumber = size + 1;
        var body = new StringBuilder();
        body.Append(pdf[^1] == (byte)'\n' ? string.Empty : "\n");
        var baseOffset = pdf.Length + body.Length;

        var offsets = new SortedDictionary<int, (long Offset, int Generation)>();
        offsets[sigNumber] = (baseOffset + body.Length, 0);
        var placeholderRange = "[0 0000000000 0000000000 0000000000]";
        body.Append(CultureInfo.InvariantCulture, $"{sigNumber} 0 obj\n<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /ETSI.CAdES.detached /ByteRange ");
        var byteRangeAt = body.Length;
        body.Append(placeholderRange).Append(" /Contents ");
        var contentsAt = body.Length;
        body.Append('<').Append('0', ContentsCapacity * 2).Append('>');
        body.Append(" /M (").Append(PdfDate(signingTime)).Append(") /Reason ").Append(PdfTextString(reason)).Append(" >>\nendobj\n");

        offsets[fieldNumber] = (baseOffset + body.Length, 0);
        body.Append(CultureInfo.InvariantCulture,
            $"{fieldNumber} 0 obj\n<< /Type /Annot /Subtype /Widget /FT /Sig /T (Signature{sigNumber}) /V {sigNumber} 0 R /Rect [0 0 0 0] /F 132 >>\nendobj\n");

        offsets[rootNumber] = (baseOffset + body.Length, rootGeneration);
        var closing = catalog.LastIndexOf(">>", StringComparison.Ordinal);
        var newCatalog = catalog[..closing] + string.Create(CultureInfo.InvariantCulture, $" /AcroForm << /Fields [{fieldNumber} 0 R] /SigFlags 3 >> ") + catalog[closing..];
        body.Append(CultureInfo.InvariantCulture, $"{rootNumber} {rootGeneration} obj\n{newCatalog}\nendobj\n");

        var xrefOffset = baseOffset + body.Length;
        body.Append("xref\n0 1\n0000000000 65535 f\r\n");
        foreach (var (number, entry) in offsets)
        {
            body.Append(CultureInfo.InvariantCulture, $"{number} 1\n{entry.Offset:D10} {entry.Generation:D5} n\r\n");
        }

        body.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {size + 2} /Root {rootNumber} {rootGeneration} R /Prev {prev}");
        if (InfoPattern().Match(trailer) is { Success: true } info)
        {
            body.Append(" /Info ").Append(info.Groups[1].Value);
        }

        if (IdPattern().Match(trailer) is { Success: true } id)
        {
            body.Append(" /ID ").Append(id.Groups[1].Value);
        }

        body.Append(CultureInfo.InvariantCulture, $" >>\nstartxref\n{xrefOffset}\n%%EOF\n");

        var output = new byte[pdf.Length + Encoding.Latin1.GetByteCount(body.ToString())];
        pdf.CopyTo(output, 0);
        Encoding.Latin1.GetBytes(body.ToString(), output.AsSpan(pdf.Length));

        var contentsStart = pdf.Length + contentsAt;
        var contentsEnd = contentsStart + (ContentsCapacity * 2) + 2;
        var range = string.Create(CultureInfo.InvariantCulture, $"[0 {contentsStart} {contentsEnd} {output.Length - contentsEnd}]").PadRight(placeholderRange.Length);
        Encoding.ASCII.GetBytes(range, output.AsSpan(pdf.Length + byteRangeAt));
        return new PreparedPdf(output, contentsStart, contentsEnd);
    }

    private static Match Required(Match match) =>
        match.Success ? match : throw new PdfNotSignableException("Trailer thiếu /Size hoặc /Root.");

    private static string CatalogDictionary(string text, int number, int generation)
    {
        var header = string.Create(CultureInfo.InvariantCulture, $"{number} {generation} obj");
        var at = -1;
        for (var i = text.IndexOf(header, StringComparison.Ordinal); i >= 0; i = text.IndexOf(header, i + 1, StringComparison.Ordinal))
        {
            if (i == 0 || !char.IsAsciiDigit(text[i - 1]))
            {
                at = i; // bản ghi sau cùng thắng (cập nhật tăng dần trước đó)
            }
        }

        if (at < 0)
        {
            throw new PdfNotSignableException("Không thấy đối tượng Catalog.");
        }

        var start = at + header.Length;
        var end = text.IndexOf("endobj", start, StringComparison.Ordinal);
        var dictionary = end < 0 ? string.Empty : text[start..end].Trim();
        if (!dictionary.StartsWith("<<", StringComparison.Ordinal) || !dictionary.EndsWith(">>", StringComparison.Ordinal))
        {
            throw new PdfNotSignableException("Catalog không phải từ điển.");
        }

        return dictionary;
    }

    private static string PdfDate(DateTimeOffset time) =>
        "D:" + time.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z";

    // Chuỗi văn bản PDF dạng UTF-16BE có BOM, viết hex để không phải thoát ký tự.
    private static string PdfTextString(string value) =>
        "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";

    [GeneratedRegex(@"\s*(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"/Size\s+(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex SizePattern();

    [GeneratedRegex(@"/Root\s+(\d+)\s+(\d+)\s+R", RegexOptions.CultureInvariant)]
    private static partial Regex RootPattern();

    [GeneratedRegex(@"/Info\s+(\d+\s+\d+\s+R)", RegexOptions.CultureInvariant)]
    private static partial Regex InfoPattern();

    [GeneratedRegex(@"/ID\s*(\[[^\]]*\])", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    /// <summary>Tệp đã chèn chỗ giữ chữ ký.</summary>
    internal sealed record PreparedPdf(byte[] Bytes, int ContentsStart, int ContentsEnd)
    {
        public byte[] SignedContent()
        {
            var result = new byte[Bytes.Length - (ContentsEnd - ContentsStart)];
            Bytes.AsSpan(0, ContentsStart).CopyTo(result);
            Bytes.AsSpan(ContentsEnd).CopyTo(result.AsSpan(ContentsStart));
            return result;
        }

        public byte[] Complete(byte[] cms)
        {
            if (cms.Length > ContentsCapacity)
            {
                throw new PdfNotSignableException("CMS lớn hơn chỗ dành cho /Contents.");
            }

            var hex = Convert.ToHexString(cms);
            var output = (byte[])Bytes.Clone();
            Encoding.ASCII.GetBytes(hex, output.AsSpan(ContentsStart + 1));
            return output;
        }
    }

    /// <summary>Lượt một: mang giá trị băm của thuộc tính đã ký ra khỏi SignedCms.</summary>
    private sealed class HashCapturedException(byte[] hash) : Exception("Đã lấy giá trị băm cần ký.")
    {
        public byte[] Hash { get; } = hash;
    }

    /// <summary>
    /// Khoá RSA đại diện: lượt một lấy giá trị băm (ném <see cref="HashCapturedException"/>), lượt hai trả chữ ký thật
    /// sau khi kiểm giá trị băm khớp. Không xuất được tham số khoá bí mật.
    /// </summary>
    private sealed class RemoteRsa : RSA
    {
        private readonly RSA _public;
        private readonly (byte[] Hash, byte[] Signature)? _precomputed;

        public RemoteRsa(X509Certificate2 certificate, (byte[] Hash, byte[] Signature)? precomputed)
        {
            _public = certificate.GetRSAPublicKey() ?? throw new PdfNotSignableException("Chứng thư ký không dùng khoá RSA.");
            _precomputed = precomputed;
            KeySizeValue = _public.KeySize;
            LegalKeySizesValue = [new KeySizes(_public.KeySize, _public.KeySize, 0)];
        }


        public override RSAParameters ExportParameters(bool includePrivateParameters) =>
            includePrivateParameters ? throw new CryptographicException("Khoá bí mật nằm ở dịch vụ ký.") : _public.ExportParameters(false);

        public override void ImportParameters(RSAParameters parameters) => throw new NotSupportedException();

        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding)
        {
            if (hashAlgorithm != HashAlgorithmName.SHA256 || padding != RSASignaturePadding.Pkcs1)
            {
                throw new CryptographicException("Dịch vụ ký chỉ nhận SHA-256 với RSASSA-PKCS1-v1_5.");
            }

            if (_precomputed is not { } done)
            {
                throw new HashCapturedException((byte[])hash.Clone());
            }

            if (!done.Hash.AsSpan().SequenceEqual(hash) || !_public.VerifyHash(hash, done.Signature, hashAlgorithm, padding))
            {
                throw new CryptographicException("Chữ ký của dịch vụ ký không khớp dữ liệu cần ký.");
            }

            return done.Signature;
        }

        public override bool TrySignHash(ReadOnlySpan<byte> hash, Span<byte> destination, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding, out int bytesWritten)
        {
            var signature = SignHash(hash.ToArray(), hashAlgorithm, padding);
            if (signature.Length > destination.Length)
            {
                bytesWritten = 0;
                return false;
            }

            signature.CopyTo(destination);
            bytesWritten = signature.Length;
            return true;
        }

        public override bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
            _public.VerifyHash(hash, signature, hashAlgorithm, padding);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _public.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
