using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gddd.Errors;
using Gddd.Outbox;
using Identity.Domain;

namespace Identity.Application;

/// <summary>
/// Định danh công dân đọc từ token realm công dân do Keycloak môi giới VNeID (D-08). Đây là nguồn duy nhất của
/// họ tên, số định danh, ngày sinh, nơi thường trú, mức định danh (ràng buộc 4, 8; docs/05 mục 5.3).
/// </summary>
public sealed record CitizenClaims(
    string VneidSubjectId,
    string FullName,
    string NationalId,
    DateOnly? DateOfBirth,
    string? ResidenceAdminUnitCode,
    IdentityLevel IdentityLevel);

/// <summary>Đọc và xác minh token realm công dân (chữ ký theo JWKS, iss, aud, thời hạn).</summary>
public interface ICitizenTokenReader
{
    /// <summary>Định danh từ token; token không hợp lệ thì ném <see cref="TokenRejectedException"/>.</summary>
    Task<CitizenClaims> ReadAsync(TokenSet tokens, CancellationToken cancellationToken);
}

/// <summary>Công dân đã đăng nhập.</summary>
public sealed record CitizenPrincipal(Citizen Citizen, RequestMeta Meta)
{
    /// <summary>Tác nhân; nhãn là số định danh đã che (QT-E3), không phải họ tên.</summary>
    public EventActor Actor => EventActor.Citizen(Citizen.Id, Citizen.NationalIdMasked);
}

/// <summary>Kênh và địa chỉ nhận thông báo của một công dân (giá trị đã giải mã, không ghi nhật ký).</summary>
public sealed record CitizenContactPreferences(
    Guid CitizenId,
    AccountStatus AccountStatus,
    IReadOnlyList<string> NotificationChannels,
    IReadOnlyList<string> NotificationTopics,
    string? Phone,
    string? Email);

/// <summary>Kết quả đăng nhập VNeID.</summary>
public sealed record CitizenLogin(TokenSet Tokens, Citizen Citizen, bool RequiresOnboarding);

/// <summary>Địa chỉ chuyển hướng tới VNeID qua realm công dân.</summary>
public sealed record AuthorizeUrl(Uri Url, string State, string CodeChallenge);

/// <summary>Một mục đồng ý trong yêu cầu hoàn thiện hồ sơ.</summary>
public sealed record ConsentInput(ConsentPurpose Purpose, bool Granted, string? PolicyVersion);

/// <summary>Hoàn thiện hồ sơ (POST /me/onboarding).</summary>
public sealed record OnboardingCommand(
    string? Phone,
    string? Email,
    IReadOnlyList<NotificationChannel>? NotificationChannels,
    IReadOnlyList<string>? NotificationTopics,
    string? ActingAs,
    Guid? OrganizationId,
    IReadOnlyList<ConsentInput>? Consents,
    string? AcceptedTermsVersion);

/// <summary>Cập nhật liên hệ (PATCH /me/contact).</summary>
public sealed record ContactCommand(string? Phone, string? Email, IReadOnlyList<NotificationChannel>? NotificationChannels, IReadOnlyList<string>? NotificationTopics);

/// <summary>Tuỳ chọn luồng đăng nhập công dân.</summary>
public sealed record CitizenLoginPolicy
{
    /// <summary>
    /// Danh sách redirect_uri được chấp nhận (chặn chuyển hướng mở): cổng web và ứng dụng điện thoại, mỗi cổng một phần
    /// tử (docs/04 QT-VR2, QT-VR7). CẦN CHỐT: T2.2-REDIRECT-URIS, CC-228 (ứng dụng: sangddcantho://dang-nhap/xu-ly).
    /// </summary>
    public IReadOnlyList<Uri> AllowedRedirectUris { get; init; } = [];

    /// <summary>
    /// So khớp tuyệt đối từng phần tử (QT-VR2): cùng chuỗi địa chỉ tuyệt đối, không ký tự đại diện, không nhận phần
    /// "#" (Uri.Equals bỏ qua fragment nên không dùng Contains).
    /// </summary>
    public bool IsAllowed(Uri? redirectUri) =>
        redirectUri is { IsAbsoluteUri: true } uri
        && uri.Fragment.Length == 0
        && !uri.OriginalString.Contains('#', StringComparison.Ordinal)
        && AllowedRedirectUris.Any(a => a.IsAbsoluteUri && string.Equals(a.AbsoluteUri, uri.AbsoluteUri, StringComparison.Ordinal));

    /// <summary>Thời hạn của state giữa hai bước (tham số kỹ thuật, đề xuất của service).</summary>
    public TimeSpan StateTtl { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>Hồ sơ công dân: đăng nhập VNeID, thông tin của mình, hoàn thiện hồ sơ, liên hệ, đồng ý.</summary>
public sealed partial class CitizenService(
    IIdentityStore store,
    IPiiProtector pii,
    IKeycloakTokens tokens,
    ICitizenTokenReader tokenReader,
    IAuthStateStore states,
    CitizenLoginPolicy policy,
    IOpenCaseLookup openCases,
    TimeProvider time)
{
    /// <summary>Chủ đề thông báo hợp lệ (Citizen.notification_topics trong OpenAPI).</summary>
    public static readonly IReadOnlySet<string> Topics = new HashSet<string>(StringComparer.Ordinal) { "case_state", "supplement", "financial", "area_news" };

    /// <summary>Chủ đề không tắt được: yêu cầu bổ sung có thời hạn 15 ngày (QT-ID3).</summary>
    public const string SupplementTopic = "supplement";

    /// <summary>Mô tả mục đích đồng ý (consent.purpose_text). Chuỗi hiển thị, đề xuất của service.</summary>
    public static string PurposeText(ConsentPurpose purpose) => purpose switch
    {
        ConsentPurpose.CaseProcessing => "Xử lý hồ sơ giao dịch quyền sử dụng đất",
        ConsentPurpose.CaseNotification => "Gửi thông báo về tiến trình hồ sơ",
        ConsentPurpose.PolicyNewsletter => "Gửi tin về chính sách đất đai",
        ConsentPurpose.PricePublication => "Gửi tin về bảng giá đất",
        ConsentPurpose.Analytics => "Thống kê, phân tích chất lượng dịch vụ",
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };

    /// <summary>Bước 1: địa chỉ uỷ quyền của realm công dân kèm state và PKCE S256.</summary>
    public async Task<AuthorizeUrl> BuildAuthorizeUrlAsync(Uri? redirectUri, CancellationToken cancellationToken)
    {
        if (redirectUri is null || !policy.IsAllowed(redirectUri))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("redirect_uri", "not_allowed")]);
        }

        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Challenge(verifier);
        await states.SaveAsync(state, new AuthState(verifier, challenge, redirectUri), policy.StateTtl, cancellationToken).ConfigureAwait(false);
        return new AuthorizeUrl(tokens.BuildCitizenAuthorizeUrl(redirectUri, state, challenge), state, challenge);
    }

    /// <summary>
    /// Bước 2: đổi code của realm công dân lấy token, đọc định danh mức 2, tạo hoặc cập nhật citizen, ghi nhật ký
    /// đăng nhập. Không gọi thẳng VNeID, không có mật khẩu.
    /// </summary>
    public async Task<CitizenLogin> CompleteLoginAsync(string? code, string? state, RequestMeta meta, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(meta);
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        // code_verifier do sàn sinh ở authorize-url và giữ theo state (một lần dùng, hết hạn theo StateTtl); trình
        // duyệt không cầm code_verifier, giá trị client gửi kèm bị bỏ qua (contracts/openapi, task T2.C2).
        var saved = await states.TakeAsync(state, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.AuthTokenInvalid);
        var verifier = saved.CodeVerifier;

        TokenSet tokenSet;
        CitizenClaims claims;
        try
        {
            tokenSet = await tokens.ExchangeCitizenCodeAsync(code, verifier, saved.RedirectUri, cancellationToken).ConfigureAwait(false);
            claims = await tokenReader.ReadAsync(tokenSet, cancellationToken).ConfigureAwait(false);
        }
        catch (TokenRejectedException ex)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid, innerException: ex);
        }

        if (claims.IdentityLevel != IdentityLevel.Level2)
        {
            throw new GdddException(ErrorCodes.AuthIdentityLevelInsufficient);
        }

        var now = time.GetUtcNow();
        var citizen = await UpsertAsync(claims, cancellationToken).ConfigureAwait(false);
        if (citizen.AccountStatus != AccountStatus.Active)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        citizen.LastLoginAt = now;
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.Auth,
                ActionCode = "login.succeeded",
                ActionLabel = "Công dân đăng nhập bằng VNeID",
                TargetType = "citizen",
                TargetId = citizen.Id,
                TargetLabel = citizen.NationalIdMasked,
                ClientIp = meta.ClientIp,
                UserAgent = meta.UserAgent,
                Details = new JsonObject { ["identity_provider"] = "vneid", ["identity_level"] = EnumText.Of(claims.IdentityLevel) },
            },
            EventActor.Citizen(citizen.Id, citizen.NationalIdMasked),
            meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CitizenLogin(tokenSet, citizen, citizen.OnboardingCompletedAt is null);
    }

    /// <summary>Làm mới token ở realm đã cấp (xác định theo iss của refresh_token).</summary>
    public async Task<TokenSet> RefreshAsync(Realm? realm, string? refreshToken, CancellationToken cancellationToken)
    {
        if (realm is null || string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        try
        {
            return await tokens.RefreshAsync(realm.Value, refreshToken, cancellationToken).ConfigureAwait(false);
        }
        catch (TokenRejectedException ex)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid, innerException: ex);
        }
    }

    /// <summary>
    /// Đăng xuất: kết thúc phiên ở realm công dân khi có refresh_token, ghi nhật ký đăng nhập. Keycloak không
    /// khả dụng thì vẫn ghi đăng xuất và để token truy cập tự hết hạn (tuổi thọ ngắn, D-08).
    /// </summary>
    public async Task<DateTimeOffset> LogoutAsync(CitizenPrincipal principal, string? refreshToken, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            try
            {
                await tokens.LogoutAsync(Realm.Citizens, refreshToken, cancellationToken).ConfigureAwait(false);
            }
            catch (TokenRejectedException ex)
            {
                throw new GdddException(ErrorCodes.AuthTokenInvalid, innerException: ex);
            }
        }

        var now = time.GetUtcNow();
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.Auth,
                ActionCode = "session.logout",
                ActionLabel = "Công dân đăng xuất",
                TargetType = "citizen",
                TargetId = principal.Citizen.Id,
                TargetLabel = principal.Citizen.NationalIdMasked,
                ClientIp = principal.Meta.ClientIp,
                UserAgent = principal.Meta.UserAgent,
            },
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return now;
    }

    /// <summary>Công dân của token; không có thì AUTH_TOKEN_INVALID.</summary>
    public async Task<CitizenPrincipal> AuthenticateAsync(string? vneidSubjectId, RequestMeta meta, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vneidSubjectId))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var citizen = await store.FindCitizenByVneidAsync(vneidSubjectId, cancellationToken).ConfigureAwait(false);
        if (citizen is null || citizen.AccountStatus != AccountStatus.Active)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        return new CitizenPrincipal(citizen, meta);
    }

    /// <summary>Hoàn thiện hồ sơ: liên hệ, kênh, chủ đề, đồng ý (QT-ID1..QT-ID4).</summary>
    public async Task<Citizen> OnboardAsync(CitizenPrincipal principal, OnboardingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ErrorDetail>();
        if (command.Phone is null || !PhonePattern().IsMatch(command.Phone))
        {
            errors.Add(new ErrorDetail("phone", "pattern"));
        }

        ValidateEmail(errors, command.Email);
        ValidateTopics(errors, command.NotificationTopics);
        if (string.IsNullOrWhiteSpace(command.AcceptedTermsVersion))
        {
            errors.Add(new ErrorDetail("accepted_terms_version", "required"));
        }

        var consents = command.Consents ?? [];
        if (consents.Count == 0)
        {
            errors.Add(new ErrorDetail("consents", "min_items"));
        }

        if (consents.Any(c => string.IsNullOrWhiteSpace(c.PolicyVersion)))
        {
            errors.Add(new ErrorDetail("consents.policy_version", "required"));
        }

        // QT-ID2: mục đích case_processing là bắt buộc.
        if (!consents.Any(c => c.Purpose == ConsentPurpose.CaseProcessing && c.Granted))
        {
            errors.Add(new ErrorDetail("consents", "case_processing_required"));
        }

        var actingAs = command.ActingAs ?? "individual";
        Organization? organization = null;
        switch (actingAs)
        {
            case "individual" or "delegate":
                break;
            case "organization_representative":
                // CẦN CHỐT: T2.2-ORG-LINK — token VNeID chưa mang định danh tổ chức của chính người này (QT-ID4);
                // tạm chỉ kiểm tổ chức có trong identity.organization.
                organization = command.OrganizationId is { } orgId ? await store.FindOrganizationAsync(orgId, cancellationToken).ConfigureAwait(false) : null;
                if (organization is null)
                {
                    errors.Add(new ErrorDetail("organization_id", "unknown_organization"));
                }

                break;
            default:
                errors.Add(new ErrorDetail("acting_as", "invalid"));
                break;
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var citizen = principal.Citizen;
        var now = time.GetUtcNow();
        await ApplyContactAsync(citizen, command.Phone, command.Email, cancellationToken).ConfigureAwait(false);
        ApplyPreferences(citizen, command.NotificationChannels, command.NotificationTopics);
        citizen.RepresentedOrganizationId = organization?.Id;
        citizen.OnboardingCompletedAt ??= now;
        citizen.Version++;

        var existing = await store.ConsentsAsync(citizen.Id, cancellationToken).ConfigureAwait(false);
        foreach (var input in consents)
        {
            ApplyConsent(citizen.Id, existing, input, now);
        }

        store.RecordAudit(
            CitizenAudit(principal, "citizen.onboarding", "Công dân hoàn thiện hồ sơ", new JsonObject
            {
                ["accepted_terms_version"] = command.AcceptedTermsVersion,
                ["acting_as"] = actingAs,
                ["consents"] = new JsonArray([.. consents.Select(c => (JsonNode?)new JsonObject
                {
                    ["purpose"] = EnumText.Of(c.Purpose),
                    ["granted"] = c.Granted,
                    ["policy_version"] = c.PolicyVersion,
                })]),
            }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return citizen;
    }

    /// <summary>Cập nhật số điện thoại, thư điện tử, kênh và chủ đề thông báo.</summary>
    public async Task<Citizen> UpdateContactAsync(CitizenPrincipal principal, ContactCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ErrorDetail>();
        if (command.Phone is not null && !PhonePattern().IsMatch(command.Phone))
        {
            errors.Add(new ErrorDetail("phone", "pattern"));
        }

        ValidateEmail(errors, command.Email);
        ValidateTopics(errors, command.NotificationTopics);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var citizen = principal.Citizen;
        await ApplyContactAsync(citizen, command.Phone, command.Email, cancellationToken).ConfigureAwait(false);
        ApplyPreferences(citizen, command.NotificationChannels, command.NotificationTopics);
        citizen.Version++;
        store.RecordAudit(
            CitizenAudit(principal, "account.contact.update", "Công dân cập nhật thông tin liên hệ", new JsonObject
            {
                ["phone_changed"] = command.Phone is not null,
                ["email_changed"] = command.Email is not null,
            }),
            principal.Actor,
            principal.Meta.RequestId,
            time.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return citizen;
    }

    /// <summary>Đồng ý của công dân.</summary>
    public Task<IReadOnlyList<Consent>> ListConsentsAsync(CitizenPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return store.ConsentsAsync(principal.Citizen.Id, cancellationToken);
    }

    /// <summary>Cấp đồng ý cho một mục đích.</summary>
    public async Task<Consent> GrantConsentAsync(CitizenPrincipal principal, ConsentPurpose? purpose, string? policyVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (purpose is null || string.IsNullOrWhiteSpace(policyVersion))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(purpose is null ? "purpose" : "policy_version", "required")]);
        }

        var now = time.GetUtcNow();
        var existing = await store.ConsentsAsync(principal.Citizen.Id, cancellationToken).ConfigureAwait(false);
        var consent = ApplyConsent(principal.Citizen.Id, existing, new ConsentInput(purpose.Value, true, policyVersion), now)!;
        store.RecordAudit(
            CitizenAudit(principal, "privacy.consent.grant", "Công dân cấp đồng ý xử lý dữ liệu cá nhân",
                new JsonObject { ["purpose"] = EnumText.Of(purpose.Value), ["policy_version"] = policyVersion }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return consent;
    }

    /// <summary>
    /// Rút lại đồng ý. Không xoá hồ sơ đã nộp: hồ sơ giao dịch là tài liệu lưu trữ nhà nước (QT-PR7). case_processing là
    /// mục đích bắt buộc, chỉ rút được khi không còn hồ sơ chưa kết thúc (contracts/openapi DELETE /me/consents/{purpose});
    /// hỏi CaseAccessService.HasOpenCases của transaction-service (task T4.2 thay CẦN CHỐT T2.2-CONSENT-OPEN-CASES).
    /// Còn hồ sơ thì PERMISSION_DENIED; không hỏi được thì INTEGRATION_UNAVAILABLE, không đoán.
    /// </summary>
    public async Task<Consent> WithdrawConsentAsync(CitizenPrincipal principal, ConsentPurpose purpose, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (purpose == ConsentPurpose.CaseProcessing
            && await openCases.HasOpenCasesAsync(principal.Citizen.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.PermissionDenied, "Còn hồ sơ đang xử lý nên chưa rút được đồng ý xử lý hồ sơ.");
        }

        var existing = await store.ConsentsAsync(principal.Citizen.Id, cancellationToken).ConfigureAwait(false);
        var consent = existing.FirstOrDefault(c => c.Purpose == purpose && c.Status == ConsentStatus.Granted)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var now = time.GetUtcNow();
        consent.Status = ConsentStatus.Withdrawn;
        consent.WithdrawnAt = now;
        consent.WithdrawReason = "Công dân rút lại đồng ý";
        consent.Version++;
        store.RecordAudit(
            CitizenAudit(principal, "privacy.consent.withdraw", "Công dân rút lại đồng ý xử lý dữ liệu cá nhân",
                new JsonObject { ["purpose"] = EnumText.Of(purpose), ["is_mandatory"] = consent.IsMandatory }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return consent;
    }

    /// <summary>
    /// Công dân theo claim vneid_subject_id (AccessService.ResolveCitizenBySubject). Không có thì NOT_FOUND. Không
    /// lọc theo trạng thái: bên gọi quyết định theo account_status trả về.
    /// </summary>
    public async Task<Citizen> ResolveBySubjectAsync(string? vneidSubjectId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vneidSubjectId))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("vneid_subject_id", "required")]);
        }

        return await store.FindCitizenByVneidAsync(vneidSubjectId.Trim(), cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
    }

    /// <summary>
    /// Danh tính người ký của công dân cho yêu cầu ký từ xa và đối chiếu chứng thư (AccessService.GetCitizenSignerIdentity,
    /// task T2.C11). Chỉ document-service được gọi (bên gọi kiểm ở <see cref="InternalCallerPolicy"/>). Id sai dạng:
    /// VALIDATION_FAILED; không có công dân: NOT_FOUND. Không lọc theo trạng thái: bên gọi quyết định theo account_status.
    /// </summary>
    public async Task<CitizenSignerIdentity> SignerIdentityAsync(string? citizenId, CancellationToken cancellationToken)
    {
        var id = Guid.TryParse(citizenId, out var parsed)
            ? parsed
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("citizen_id", "invalid_uuid")]);
        var citizen = await store.FindCitizenAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var nationalId = await pii.DecryptAsync(citizen.NationalIdEnc, cancellationToken).ConfigureAwait(false);
        return new CitizenSignerIdentity(citizen.Id, nationalId, citizen.FullName, citizen.AccountStatus);
    }

    /// <summary>
    /// Kênh, chủ đề và địa chỉ nhận thông báo đã giải mã (AccessService.GetCitizenContactPreferences, CC-154). Chỉ
    /// dùng cho notification-service; không ghi giá trị trả về vào nhật ký.
    /// </summary>
    public async Task<CitizenContactPreferences> ContactPreferencesAsync(Guid citizenId, CancellationToken cancellationToken)
    {
        var citizen = await store.FindCitizenAsync(citizenId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var phone = citizen.PhoneEnc is { Length: > 0 } p ? await pii.DecryptAsync(p, cancellationToken).ConfigureAwait(false) : null;
        var email = citizen.EmailEnc is { Length: > 0 } e ? await pii.DecryptAsync(e, cancellationToken).ConfigureAwait(false) : null;
        return new CitizenContactPreferences(
            citizen.Id,
            citizen.AccountStatus,
            [.. citizen.NotificationChannels.Select(EnumText.Of)],
            [.. citizen.NotificationTopics],
            phone,
            email);
    }

    /// <summary>Dạng che của thư điện tử và ngày sinh (giải mã tạm trong bộ nhớ, không trả dạng rõ).</summary>
    public async Task<(string? EmailMasked, string? DateOfBirthMasked)> MasksAsync(Citizen citizen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(citizen);
        string? email = null;
        string? dob = null;
        if (citizen.EmailEnc is { Length: > 0 } emailEnc)
        {
            email = Masking.Email(await pii.DecryptAsync(emailEnc, cancellationToken).ConfigureAwait(false));
        }

        if (citizen.DateOfBirthEnc is { Length: > 0 } dobEnc
            && DateOnly.TryParseExact(await pii.DecryptAsync(dobEnc, cancellationToken).ConfigureAwait(false), "yyyy-MM-dd", out var date))
        {
            dob = Masking.DateOfBirth(date);
        }

        return (email, dob);
    }

    /// <summary>S256 theo RFC 7636.</summary>
    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private async Task<Citizen> UpsertAsync(CitizenClaims claims, CancellationToken cancellationToken)
    {
        var citizen = await store.FindCitizenByVneidAsync(claims.VneidSubjectId, cancellationToken).ConfigureAwait(false);
        var hash = pii.HashNationalId(claims.NationalId);
        if (citizen is null)
        {
            citizen = new Citizen { Id = Guid.CreateVersion7(), VneidSubjectId = claims.VneidSubjectId };
            store.AddCitizen(citizen);
        }
        else
        {
            citizen.Version++;
        }

        citizen.FullName = claims.FullName;
        if (!citizen.NationalIdHash.AsSpan().SequenceEqual(hash))
        {
            citizen.NationalIdEnc = await pii.EncryptAsync(claims.NationalId, cancellationToken).ConfigureAwait(false);
            citizen.NationalIdHash = hash;
            citizen.NationalIdMasked = Masking.NationalId(claims.NationalId);
        }

        citizen.DateOfBirthEnc = claims.DateOfBirth is { } dob
            ? await pii.EncryptAsync(dob.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false)
            : null;
        citizen.ResidenceAdminUnitCode = claims.ResidenceAdminUnitCode;
        citizen.IdentityLevel = claims.IdentityLevel;
        return citizen;
    }

    private async Task ApplyContactAsync(Citizen citizen, string? phone, string? email, CancellationToken cancellationToken)
    {
        if (phone is not null)
        {
            citizen.PhoneEnc = await pii.EncryptAsync(phone, cancellationToken).ConfigureAwait(false);
            citizen.PhoneHash = pii.HashContact(phone);
            citizen.PhoneMasked = Masking.Phone(phone);
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            var normalized = email.Trim().ToLowerInvariant();
            citizen.EmailEnc = await pii.EncryptAsync(normalized, cancellationToken).ConfigureAwait(false);
            citizen.EmailHash = pii.HashContact(normalized);
        }
    }

    private static void ApplyPreferences(Citizen citizen, IReadOnlyList<NotificationChannel>? channels, IReadOnlyList<string>? topics)
    {
        if (channels is { Count: > 0 })
        {
            citizen.NotificationChannels = [.. channels.Distinct()];
        }

        if (topics is not null)
        {
            // QT-ID3: luôn chứa supplement; gửi thiếu thì tự thêm.
            citizen.NotificationTopics = [.. topics.Append(SupplementTopic).Distinct(StringComparer.Ordinal)];
        }
    }

    private Consent? ApplyConsent(Guid citizenId, IReadOnlyList<Consent> existing, ConsentInput input, DateTimeOffset now)
    {
        var current = existing.FirstOrDefault(c => c.Purpose == input.Purpose && c.Status == ConsentStatus.Granted);
        if (input.Granted)
        {
            if (current is not null && current.PolicyVersion == input.PolicyVersion)
            {
                return current;
            }

            if (current is not null)
            {
                current.Status = ConsentStatus.Withdrawn;
                current.WithdrawnAt = now;
                current.WithdrawReason = "Thay bằng đồng ý theo phiên bản chính sách mới";
                current.Version++;
            }

            var consent = new Consent
            {
                Id = Guid.CreateVersion7(),
                CitizenId = citizenId,
                Purpose = input.Purpose,
                PurposeText = PurposeText(input.Purpose),
                IsMandatory = input.Purpose == ConsentPurpose.CaseProcessing,
                PolicyVersion = input.PolicyVersion!,
                Status = ConsentStatus.Granted,
                GrantedAt = now,
            };
            store.AddConsent(consent);
            return consent;
        }

        if (current is not null && !current.IsMandatory)
        {
            current.Status = ConsentStatus.Withdrawn;
            current.WithdrawnAt = now;
            current.Version++;
        }

        return current;
    }

    private static AuditEntry CitizenAudit(CitizenPrincipal principal, string code, string label, JsonObject details) => new()
    {
        Category = AuditCategory.DataEdit,
        ActionCode = code,
        ActionLabel = label,
        TargetType = "citizen",
        TargetId = principal.Citizen.Id,
        TargetLabel = principal.Citizen.NationalIdMasked,
        ClientIp = principal.Meta.ClientIp,
        UserAgent = principal.Meta.UserAgent,
        Details = details,
    };

    private static void ValidateEmail(List<ErrorDetail> errors, string? email)
    {
        if (!string.IsNullOrWhiteSpace(email) && !EmailPattern().IsMatch(email.Trim()))
        {
            errors.Add(new ErrorDetail("email", "format"));
        }
    }

    private static void ValidateTopics(List<ErrorDetail> errors, IReadOnlyList<string>? topics)
    {
        if (topics is not null && topics.Any(t => !Topics.Contains(t)))
        {
            errors.Add(new ErrorDetail("notification_topics", "invalid"));
        }
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("^0[0-9]{9}$", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();
}
