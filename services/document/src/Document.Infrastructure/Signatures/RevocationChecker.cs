using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Kết luận kiểm thu hồi cả chuỗi.</summary>
public enum ChainRevocationOutcome
{
    /// <summary>Không chứng thư nào bị thu hồi trước thời điểm kiểm.</summary>
    Good,

    /// <summary>Có chứng thư bị thu hồi trước thời điểm kiểm, hoặc nguồn thu hồi không biết chứng thư.</summary>
    Revoked,

    /// <summary>Chứng thư không có địa chỉ OCSP hay CRL nào.</summary>
    NoRevocationInfo,

    /// <summary>OCSP và CRL đều không dùng được.</summary>
    Unavailable,
}

/// <summary>Kết quả kiểm thu hồi.</summary>
/// <param name="Outcome">Kết luận.</param>
/// <param name="Evidence">Bằng chứng từng chứng thư: nguồn (ocsp, crl), thisUpdate, phản hồi OCSP base64.</param>
public sealed record ChainRevocationResult(ChainRevocationOutcome Outcome, JsonArray Evidence);

/// <summary>
/// Kiểm trạng thái thu hồi từng chứng thư của chuỗi (trừ gốc): OCSP trước, CRL làm dự phòng khi OCSP không
/// phản hồi (docs/05 mục 5.16). Lưu phản hồi OCSP nguyên dạng làm bằng chứng (docs/09 mục 9.3).
/// </summary>
public sealed class RevocationChecker(OcspClient ocsp, CrlClient crl, IOptions<SignatureOptions> options, TimeProvider time)
{
    /// <summary>Kiểm chuỗi <paramref name="chain"/> (chứng thư cuối trước, gốc sau cùng) tại <paramref name="validationTime"/>.</summary>
    public async Task<ChainRevocationResult> CheckAsync(IReadOnlyList<X509Certificate2> chain, DateTimeOffset validationTime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chain);
        var evidence = new JsonArray();
        for (var i = 0; i < chain.Count - 1; i++)
        {
            var (outcome, item) = await CheckOneAsync(chain[i], chain[i + 1], validationTime, cancellationToken);
            evidence.Add(item);
            if (outcome != ChainRevocationOutcome.Good)
            {
                return new ChainRevocationResult(outcome, evidence);
            }
        }

        return new ChainRevocationResult(ChainRevocationOutcome.Good, evidence);
    }

    private async Task<(ChainRevocationOutcome, JsonObject)> CheckOneAsync(
        X509Certificate2 certificate, X509Certificate2 issuer, DateTimeOffset validationTime, CancellationToken cancellationToken)
    {
        var item = new JsonObject
        {
            ["certificate_serial"] = certificate.SerialNumber.ToLowerInvariant(),
            ["subject"] = certificate.Subject,
        };
        var ocspUrls = Asn1Support.OcspUrls(certificate);
        var crlUrls = Asn1Support.CrlUrls(certificate);
        if (ocspUrls.Count == 0 && crlUrls.Count == 0)
        {
            item["source"] = "none";
            return (ChainRevocationOutcome.NoRevocationInfo, item);
        }

        var errors = new JsonArray();
        foreach (var url in ocspUrls)
        {
            try
            {
                var answer = await ocsp.QueryAsync(url, certificate, issuer, options.Value.RequireOcspNonce, cancellationToken);
                EnsureFresh(answer);
                item["source"] = "ocsp";
                item["ocsp_response_base64"] = Convert.ToBase64String(answer.Evidence);
                return (Conclude(answer, validationTime, item), item);
            }
            catch (RevocationSourceException ex)
            {
                errors.Add((JsonNode)JsonValue.Create("ocsp: " + ex.Message));
            }
        }

        foreach (var url in crlUrls)
        {
            try
            {
                var answer = await crl.QueryAsync(url, certificate, issuer, cancellationToken);
                EnsureFresh(answer);
                item["source"] = "crl";
                item["crl_sha256"] = Convert.ToHexStringLower(SHA256.HashData(answer.Evidence));
                item["crl_url"] = url.ToString();
                if (errors.Count > 0)
                {
                    item["fallback_reasons"] = errors;
                }

                return (Conclude(answer, validationTime, item), item);
            }
            catch (RevocationSourceException ex)
            {
                errors.Add((JsonNode)JsonValue.Create("crl: " + ex.Message));
            }
        }

        item["source"] = "unavailable";
        item["errors"] = errors;
        return (ChainRevocationOutcome.Unavailable, item);
    }

    private static ChainRevocationOutcome Conclude(RevocationAnswer answer, DateTimeOffset validationTime, JsonObject item)
    {
        item["this_update"] = answer.ThisUpdate.ToString("O");
        item["status"] = answer.State.ToString().ToLowerInvariant();
        if (answer.RevokedAt is { } revokedAt)
        {
            item["revoked_at"] = revokedAt.ToString("O");
        }

        return answer.State switch
        {
            RevocationState.Good => ChainRevocationOutcome.Good,
            // Thu hồi sau thời điểm ký có dấu thời gian tin cậy: chữ ký đã tạo trước đó giữ hiệu lực (docs/09 mục 9.3 ý 4, 5).
            RevocationState.Revoked when answer.RevokedAt > validationTime => ChainRevocationOutcome.Good,
            _ => ChainRevocationOutcome.Revoked,
        };
    }

    private void EnsureFresh(RevocationAnswer answer)
    {
        var now = time.GetUtcNow();
        var skew = options.Value.ClockSkew;
        if (answer.ThisUpdate > now + skew || (answer.NextUpdate is { } next && next < now - skew))
        {
            throw new RevocationSourceException("Thông tin thu hồi đã cũ hoặc ở tương lai.");
        }
    }
}
