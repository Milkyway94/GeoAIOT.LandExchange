using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Kịch bản yêu cầu ký từ xa (docs/05 mục 5.16) điều khiển được từng bước trong kiểm thử. Chỉ chặn lời mời của tài khoản
/// ký có trong <see cref="Accounts"/> hoặc <see cref="NoAccount"/>; mọi lời mời khác đi thẳng tới giả lập CA thật
/// (infra/mocks/ca, có <c>/ca/v1/sign-requests</c> từ T2.20, tự xác nhận sau <c>CA_MOCK_SIGN_CONFIRM_DELAY</c>). Khi
/// người ký "xác nhận" thì ký thật ở giả lập CA (POST /ca/v1/signatures) bằng hồ sơ khoá ứng với tài khoản ký, để
/// document-service kiểm bản ghi chữ ký thật. Dữ liệu là dữ liệu giả lập.
/// </summary>
public sealed class SignRequestScript
{
    /// <summary>Đang chờ người ký.</summary>
    public const string Pending = "pending";

    /// <summary>Người ký xác nhận: ký thật ở giả lập CA.</summary>
    public const string Confirm = "confirm";

    /// <summary>Người ký từ chối.</summary>
    public const string Decline = "decline";

    /// <summary>Nhà cung cấp từ chối vì lý do khác.</summary>
    public const string ProviderReject = "provider_reject";

    /// <summary>Nhà cung cấp báo hết hạn.</summary>
    public const string Expire = "expire";

    /// <summary>Nhà cung cấp báo hết hạn vì sàn đã huỷ lời mời (reason cancelled_by_relying_party, QT-SR10).</summary>
    public const string CancelledByRelyingParty = "cancelled_by_relying_party";

    /// <summary>
    /// Tiền tố hồ sơ khoá công dân ở giả lập CA (<c>citizen:&lt;số định danh&gt;</c>, chứng thư mang UID <c>CCCD:...</c>).
    /// Khoá sinh khi giả lập nhận lời mời ký đầu tiên cho số định danh đó; bộ chặn tự gửi một lời mời thật trước khi ký.
    /// </summary>
    public const string CitizenKeyPrefix = "citizen:";

    /// <summary>Tài khoản ký (signer_ref) → hồ sơ khoá của giả lập CA dùng khi ký.</summary>
    public ConcurrentDictionary<string, string> Accounts { get; } = new(StringComparer.Ordinal);

    /// <summary>Tài khoản ký không có ở nhà cung cấp (404).</summary>
    public ConcurrentDictionary<string, bool> NoAccount { get; } = new(StringComparer.Ordinal);

    /// <summary>Kết cục theo signer_ref; mặc định <see cref="Pending"/>.</summary>
    public ConcurrentDictionary<string, string> Outcomes { get; } = new(StringComparer.Ordinal);

    /// <summary>Thời hạn nhà cung cấp trả về theo signer_ref (mặc định bằng thời hạn được xin).</summary>
    public ConcurrentDictionary<string, TimeSpan> ProviderLifetimes { get; } = new(StringComparer.Ordinal);

    /// <summary>Lời mời đã tạo: request_id → (signer_ref, hash base64, display_text).</summary>
    public ConcurrentDictionary<string, (string SignerRef, string Hash, string DisplayText)> Requests { get; } = new(StringComparer.Ordinal);

    /// <summary>Lời mời đã huỷ.</summary>
    public ConcurrentBag<string> Cancelled { get; } = [];

    /// <summary>Nhà cung cấp không phản hồi (5xx).</summary>
    public bool Down { get; set; }

    internal ConcurrentDictionary<string, string> Signatures { get; } = new(StringComparer.Ordinal);
}

/// <summary>Bộ chặn HTTP cho <see cref="SignRequestScript"/>; mọi đường khác đi thẳng tới giả lập CA.</summary>
internal sealed class FakeSignRequestHandler(SignRequestScript script) : DelegatingHandler
{
    private const string Prefix = "/ca/v1/sign-requests";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (!path.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        if (script.Down)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        if (request.Method == HttpMethod.Post && path == Prefix)
        {
            var json = await request.Content!.ReadAsStringAsync(cancellationToken);
            var body = JsonNode.Parse(json)!.AsObject();
            var signerRef = body["signer_ref"]!.GetValue<string>();
            if (!script.Accounts.ContainsKey(signerRef) && !script.NoAccount.ContainsKey(signerRef))
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                return await base.SendAsync(request, cancellationToken);
            }

            return Create(body);
        }

        var rest = path[(Prefix.Length + 1)..];
        var id = rest.EndsWith("/cancel", StringComparison.Ordinal) ? rest[..^"/cancel".Length] : rest;
        if (!script.Requests.ContainsKey(Uri.UnescapeDataString(id)))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        if (request.Method == HttpMethod.Post && rest.EndsWith("/cancel", StringComparison.Ordinal))
        {
            script.Cancelled.Add(Uri.UnescapeDataString(rest[..^"/cancel".Length]));
            return Json(HttpStatusCode.OK, new JsonObject { ["status"] = "cancelled" });
        }

        return await StateAsync(request, Uri.UnescapeDataString(rest), cancellationToken);
    }

    private HttpResponseMessage Create(JsonObject body)
    {
        var signerRef = body["signer_ref"]!.GetValue<string>();
        if (!script.Accounts.ContainsKey(signerRef))
        {
            return Json(HttpStatusCode.NotFound, new JsonObject { ["error"] = "signer_not_found" });
        }

        var id = "sr-" + Guid.NewGuid().ToString("N");
        script.Requests[id] = (signerRef, body["hash"]!.GetValue<string>(), body["display_text"]!.GetValue<string>());
        var lifetime = script.ProviderLifetimes.TryGetValue(signerRef, out var custom)
            ? custom
            : TimeSpan.FromSeconds(body["expires_in_seconds"]!.GetValue<int>());
        return Json(HttpStatusCode.Created, new JsonObject
        {
            ["request_id"] = id,
            ["status"] = "pending",
            ["expires_at"] = DateTimeOffset.UtcNow.Add(lifetime).ToString("O", CultureInfo.InvariantCulture),
        });
    }

    private async Task<HttpResponseMessage> StateAsync(HttpRequestMessage original, string id, CancellationToken cancellationToken)
    {
        if (!script.Requests.TryGetValue(id, out var item))
        {
            return Json(HttpStatusCode.NotFound, new JsonObject { ["error"] = "not_found" });
        }

        var outcome = script.Outcomes.GetValueOrDefault(item.SignerRef, SignRequestScript.Pending);
        var state = new JsonObject { ["request_id"] = id, ["status"] = "pending", ["signature_id"] = null, ["reason"] = null };
        switch (outcome)
        {
            case SignRequestScript.Confirm:
                state["status"] = "signed";
                state["signature_id"] = script.Signatures.TryGetValue(id, out var existing)
                    ? existing
                    : script.Signatures[id] = await SignAtCaAsync(original.RequestUri!, script.Accounts[item.SignerRef], item.Hash, cancellationToken);
                break;
            case SignRequestScript.Decline:
                state["status"] = "rejected";
                state["reason"] = "declined_by_signer";
                break;
            case SignRequestScript.ProviderReject:
                state["status"] = "rejected";
                state["reason"] = "policy_violation";
                break;
            case SignRequestScript.Expire:
                state["status"] = "expired";
                break;
            case SignRequestScript.CancelledByRelyingParty:
                state["status"] = "expired";
                state["reason"] = "cancelled_by_relying_party";
                break;
        }

        return Json(HttpStatusCode.OK, state);
    }

    private async Task<string> SignAtCaAsync(Uri origin, string keyId, string hash, CancellationToken cancellationToken)
    {
        if (keyId.StartsWith(SignRequestScript.CitizenKeyPrefix, StringComparison.Ordinal))
        {
            await ProvisionCitizenKeyAsync(origin, keyId[SignRequestScript.CitizenKeyPrefix.Length..], hash, cancellationToken);
        }

        var payload = new JsonObject { ["key_id"] = keyId, ["hash_algorithm"] = "SHA-256", ["hash"] = hash };
        using var sign = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, "/ca/v1/signatures"))
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var response = await base.SendAsync(sign, cancellationToken);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!["signature_id"]!.GetValue<string>();
    }

    // Giả lập CA sinh khoá và chứng thư công dân khi nhận lời mời ký đầu tiên cho số định danh (infra/mocks/ca, T2.20).
    private async Task ProvisionCitizenKeyAsync(Uri origin, string nationalId, string hash, CancellationToken cancellationToken)
    {
        var payload = new JsonObject
        {
            ["signer_ref"] = nationalId,
            ["hash_algorithm"] = "SHA-256",
            ["hash"] = hash,
            ["display_text"] = "Sinh tài khoản ký công dân giả lập",
            ["expires_in_seconds"] = 60,
        };
        using var invite = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, Prefix))
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var response = await base.SendAsync(invite, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
