using System.Text;
using Gddd.Document.Application;
using Gddd.Document.Infrastructure.Signatures;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Tests;

public sealed class SignatureTests : IDisposable
{
    private readonly TestPki _pki = new();
    private readonly DateTimeOffset _signingTime = DateTimeOffset.UtcNow;

    public void Dispose() => _pki.Dispose();

    private PadesVerifier Verifier(string? trustPem = null)
    {
        var options = Options.Create(new SignatureOptions { TrustAnchorsPem = trustPem ?? _pki.RootPem });
        var http = new HttpClient(_pki.Handler());
        var revocation = new RevocationChecker(new OcspClient(http), new CrlClient(http), options, TimeProvider.System);
        return new PadesVerifier(revocation, options, TimeProvider.System);
    }

    private async Task<byte[]> SignAsync(System.Security.Cryptography.X509Certificates.X509Certificate2 certificate, byte[]? pdf = null)
    {
        var signer = new LocalSigner(certificate);
        var signed = await new PadesSigner(signer).SignAsync(pdf ?? TestPdf.Create(), "officer-test", "Phê duyệt (giả lập)", _signingTime, CancellationToken.None);
        Assert.Equal(1, signer.Calls);
        return signed;
    }

    [Fact]
    public async Task Signed_pdf_keeps_original_bytes_and_verifies_valid()
    {
        using var cert = _pki.Issue("CAN BO KIEM THU");
        var original = TestPdf.Create();
        var signed = await SignAsync(cert, original);

        Assert.True(signed.AsSpan(0, original.Length).SequenceEqual(original));
        var found = Assert.Single(PdfSignatureLocator.Find(signed));
        Assert.Equal("ETSI.CAdES.detached", found.SubFilter);
        Assert.True(found.CoversWholeFile(signed.Length));

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Valid, result.Outcome);
        var item = result.Info["signatures"]![0]!;
        Assert.Equal(cert.SerialNumber.ToLowerInvariant(), item["certificate_serial"]!.GetValue<string>());
        Assert.Equal("crl", item["revocation"]![0]!["source"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unsigned_pdf_is_reported_not_signed()
    {
        var result = await Verifier().VerifyAsync(TestPdf.Create(), CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.NotSigned, result.Outcome);
    }

    [Fact]
    public async Task Tampered_content_is_invalid()
    {
        using var cert = _pki.Issue("CAN BO KIEM THU");
        var signed = await SignAsync(cert);
        var at = Encoding.Latin1.GetString(signed).IndexOf("Tai lieu", StringComparison.Ordinal);
        signed[at] = (byte)'X';

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
        Assert.Equal("signature_mismatch", result.Info["signatures"]![0]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Content_appended_after_signing_is_invalid()
    {
        using var cert = _pki.Issue("CAN BO KIEM THU");
        var signed = await SignAsync(cert);
        var appended = signed.Concat("\n% them sau khi ky\n"u8.ToArray()).ToArray();

        var result = await Verifier().VerifyAsync(appended, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
        Assert.Equal("modified_after_signing", result.Info["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Revoked_certificate_is_invalid()
    {
        using var cert = _pki.Issue("CAN BO BI THU HOI");
        var signed = await SignAsync(cert);
        _pki.Revoke(cert);

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
        Assert.Equal("certificate_revoked", result.Info["signatures"]![0]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Expired_certificate_is_expired()
    {
        using var cert = _pki.Issue("CAN BO HET HAN", notAfter: DateTimeOffset.UtcNow.AddDays(-1));
        var signed = await SignAsync(cert);

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Expired, result.Outcome);
    }

    [Fact]
    public async Task Untrusted_root_is_invalid()
    {
        using var rogue = new TestPki("CA KHONG TIN CAY");
        using var cert = rogue.Issue("NGUOI KY LA");
        var signed = await SignAsync(cert);

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
        Assert.Equal("untrusted_chain", result.Info["signatures"]![0]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Certificate_without_signing_usage_is_invalid()
    {
        using var cert = _pki.Issue("KHOA MA HOA", usage: System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.KeyEncipherment);
        var signed = await SignAsync(cert);

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
        Assert.Equal("key_usage_not_signing", result.Info["signatures"]![0]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Certificate_without_revocation_info_is_invalid()
    {
        using var cert = _pki.Issue("KHONG CO CRL", withCrl: false);
        var signed = await SignAsync(cert);

        var result = await Verifier().VerifyAsync(signed, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
        Assert.Equal("no_revocation_info", result.Info["signatures"]![0]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unavailable_revocation_sources_raise_integration_unavailable()
    {
        using var cert = _pki.Issue("CAN BO KIEM THU");
        var signed = await SignAsync(cert);
        _pki.CrlUnavailable = true;

        var ex = await Assert.ThrowsAsync<GdddException>(() => Verifier().VerifyAsync(signed, CancellationToken.None));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
    }

    [Fact]
    public async Task Malformed_byte_range_is_invalid()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Sig /ByteRange [0 10 999999 5] /Contents <00> >>\nendobj\n%%EOF\n");
        var result = await Verifier().VerifyAsync(pdf, CancellationToken.None);
        Assert.Equal(PdfSignatureOutcome.Invalid, result.Outcome);
    }

    [Fact]
    public void Pdf_with_xref_stream_is_not_signable()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /XRef >>\nendobj\nstartxref\n9\n%%EOF\n");
        Assert.Throws<PdfNotSignableException>(() => PadesSigner.Prepare(pdf, "ly do", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Ocsp_request_is_der_sequence_with_nonce()
    {
        using var cert = _pki.Issue("CAN BO KIEM THU");
        var request = OcspClient.BuildRequest(cert, _pki.Root, new byte[32]);
        Assert.Equal(0x30, request[0]);
        var reader = new System.Formats.Asn1.AsnReader(request, System.Formats.Asn1.AsnEncodingRules.DER);
        var outer = reader.ReadSequence();
        Assert.False(reader.HasData);
        var tbs = outer.ReadSequence();
        // requestList → Request → CertID { AlgorithmIdentifier, issuerNameHash, issuerKeyHash, serialNumber }
        var certId = tbs.ReadSequence().ReadSequence().ReadSequence();
        Assert.Equal("2.16.840.1.101.3.4.2.1", certId.ReadSequence().ReadObjectIdentifier());
        Assert.Equal(32, certId.ReadOctetString().Length);
        Assert.Equal(32, certId.ReadOctetString().Length);
        Assert.Equal(new System.Numerics.BigInteger(cert.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true), certId.ReadInteger());
        Assert.True(tbs.HasData); // requestExtensions [2] chứa nonce
    }
}
