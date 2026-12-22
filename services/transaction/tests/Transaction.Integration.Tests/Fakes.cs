using System.Collections.Concurrent;
using Gddd.Errors;
using Gddd.Identity.V1;
using Gddd.Outbox;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;

namespace Transaction.Integration.Tests;

/// <summary>DỮ LIỆU GIẢ LẬP: đơn vị hành chính dùng trong kiểm thử, không phải số liệu thật.</summary>
internal static class Seed
{
    public const string UnitTa = "92TA";
    public const string UnitNk = "92NK";

    /// <summary>Phường giả lập mà land-parcel-service giả trả về không có short_code (QT-C4a, task T2.6f).</summary>
    public const string UnitNoShortCode = "92GL";

    public const string Sql = """
        -- DỮ LIỆU GIẢ LẬP (kiểm thử transaction-service).
        INSERT INTO land_parcel.admin_unit (code, name, short_code, level, parent_code, status, valid_from, valid_to, legal_basis, centroid, boundary) VALUES
          ('92TA', 'Phường Tân An (giả lập)', 'TA', 'ward', '92', 'active', '2025-07-01', NULL, 'Nghị quyết 1668/NQ-UBTVQH15', NULL, NULL),
          ('92NK', 'Phường Ninh Kiều (giả lập)', 'NK', 'ward', '92', 'active', '2025-07-01', NULL, 'Nghị quyết 1668/NQ-UBTVQH15', NULL, NULL),
          ('92GL', 'Phường Giả Lập (giả lập)', 'GL', 'ward', '92', 'active', '2025-07-01', NULL, 'Nghị quyết 1668/NQ-UBTVQH15', NULL, NULL);
        """;
}

/// <summary>
/// Giả lập identity-service AccessService (GetOfficerAccessContextByExternalId, CheckDataScope). external_id của cán bộ
/// là "external-" + mã cán bộ dạng N; phiên còn hiệu lực trừ sid trong <see cref="RevokedSids"/>.
/// </summary>
public sealed class FakeOfficerAccess : IOfficerAccessProvider, IOfficerScopeChecker
{
    public static readonly Guid OfficerTa = Guid.Parse("0195f100-0000-7000-8000-0000000000a1");
    public static readonly Guid OfficerNk = Guid.Parse("0195f100-0000-7000-8000-0000000000a2");
    public static readonly Guid SystemAdmin = Guid.Parse("0195f100-0000-7000-8000-0000000000a3");
    public static readonly Guid LeaderTa = Guid.Parse("0195f100-0000-7000-8000-0000000000a4");
    public static readonly Guid OfficerTaMortgageOnly = Guid.Parse("0195f100-0000-7000-8000-0000000000a5");

    /// <summary>Cán bộ có verification_officer và unit_leader (AC-060: duyệt thường ghi verification_officer, duyệt cấp hai unit_leader).</summary>
    public static readonly Guid VerifierLeaderTa = Guid.Parse("0195f100-0000-7000-8000-0000000000a6");

    /// <summary>Lãnh đạo đơn vị Tân An có nhóm quyền tài chính (docs/06 mục 2.3; task T3.2).</summary>
    public static readonly Guid FinanceLeaderTa = Guid.Parse("0195f100-0000-7000-8000-0000000000b1");

    /// <summary>Lãnh đạo đơn vị Ninh Kiều có nhóm quyền tài chính: kiểm phạm vi địa bàn.</summary>
    public static readonly Guid FinanceLeaderNk = Guid.Parse("0195f100-0000-7000-8000-0000000000b2");

    /// <summary>Cán bộ xác thực Tân An chỉ có quyền xem tiền cọc (không ghi nhận giải ngân, hoàn trả).</summary>
    public static readonly Guid EscrowReaderTa = Guid.Parse("0195f100-0000-7000-8000-0000000000b3");

    /// <summary>Mã quyền nhóm tài chính (docs/06 mục 2.3), DỮ LIỆU GIẢ LẬP cho kiểm thử.</summary>
    public static readonly string[] FinancePermissions =
    [
        "escrow.read", "escrow.release_order", "escrow.refund_order", "escrow.manual_match", "treasury.reconcile.run", "treasury.reconcile.read",
        "case.register", "escrow.dispute.record",
    ];

    /// <summary>Cán bộ hai vai trò mà identity-service chưa trả permission_codes theo vai trò (bản trước T2.C10).</summary>
    public static readonly Guid OfficerTaLegacyIdentity = Guid.Parse("0195f100-0000-7000-8000-0000000000a7");

    /// <summary>Cán bộ Tân An được giao đủ năm hình thức, có case.register (task T3.4: bốn hình thức ngoài chuyển nhượng).</summary>
    public static readonly Guid OfficerTaAllTypes = Guid.Parse("0195f100-0000-7000-8000-0000000000a8");

    /// <summary>Lãnh đạo đơn vị Tân An xử lý khiếu nại, xem được danh tính được bảo vệ (task T4.5).</summary>
    public static readonly Guid ComplaintLeaderTa = Guid.Parse("0195f100-0000-7000-8000-0000000000d1");

    /// <summary>Cán bộ thẩm định Tân An xử lý khiếu nại, không xem danh tính được bảo vệ (task T4.5).</summary>
    public static readonly Guid ComplaintVerifierTa = Guid.Parse("0195f100-0000-7000-8000-0000000000d2");

    /// <summary>Cán bộ thẩm định Ninh Kiều xử lý khiếu nại: kiểm phạm vi địa bàn (task T4.5).</summary>
    public static readonly Guid ComplaintVerifierNk = Guid.Parse("0195f100-0000-7000-8000-0000000000d3");

    /// <summary>Lãnh đạo phạm vi toàn thành phố xử lý khiếu nại, không có complaint.view_protected (task T4.5).</summary>
    public static readonly Guid ComplaintCityLeader = Guid.Parse("0195f100-0000-7000-8000-0000000000d4");

    /// <summary>Quản trị hệ thống có nhóm quyền config.* (task T4.5), không đọc nội dung hồ sơ.</summary>
    public static readonly Guid SettingsAdmin = Guid.Parse("0195f100-0000-7000-8000-0000000000d5");

    /// <summary>Lãnh đạo đơn vị có config.business_rule: đề nghị được và bị chặn tự phê duyệt (task T4.16, QT-S8).</summary>
    public static readonly Guid SettingsLeader = Guid.Parse("0195f100-0000-7000-8000-0000000000d6");

    /// <summary>Mã quyền cấu hình (docs/06 mục 2.5), DỮ LIỆU GIẢ LẬP cho kiểm thử.</summary>
    public static readonly string[] ConfigPermissions =
        ["config.business_rule", "config.automation", "config.admin_unit", "config.land_price", "config.template", "config.integration"];

    /// <summary>
    /// Mã quyền theo vai trò (OfficerRole.permission_codes), lấy theo db/identity V001 mục 12.5 cho nhóm case.* (DỮ LIỆU GIẢ
    /// LẬP cho kiểm thử, service không viết cứng bảng này).
    /// </summary>
    public static readonly Dictionary<string, string[]> RolePermissions = new(StringComparer.Ordinal)
    {
        ["receiving_officer"] = ["case.list", "case.read", "case.intake", "case.reject", "case.request_supplement", "case.internal_note", "complaint.handle"],
        ["verification_officer"] =
        [
            "case.list", "case.read", "case.verify.claim", "case.eligibility.decide", "case.approve", "case.reject",
            "case.request_supplement", "case.reassign", "case.internal_note", "case.suspend",
            "escrow.read", "escrow.release_order", "escrow.refund_order", "escrow.manual_match", "treasury.reconcile.read",
            "case.register", "escrow.dispute.record", "complaint.handle",
        ],
        ["unit_leader"] =
        [
            "case.list", "case.read", "case.intake", "case.verify.claim", "case.eligibility.decide", "case.approve", "case.approve.dual",
            "case.reject", "case.request_supplement", "case.reassign", "case.bulk_assign", "case.internal_note", "case.suspend",
            "escrow.read", "escrow.release_order", "escrow.refund_order", "escrow.manual_match", "treasury.reconcile.run", "treasury.reconcile.read",
            "case.register", "escrow.dispute.record", "complaint.handle", "complaint.view_protected", "audit.read",
        ],
        ["system_admin"] = ["officer.manage", "system_setting.update", .. ConfigPermissions],
    };

    public static readonly string[] OfficerPermissions =
    [
        "case.list", "case.read", "case.intake", "case.verify.claim", "case.eligibility.decide", "case.approve", "case.reject",
        "case.request_supplement", "case.internal_note", "case.suspend", "case.reassign",
    ];

    private readonly Dictionary<Guid, GetOfficerAccessContextResponse> _officers = new()
    {
        [OfficerTa] = Build(OfficerTa, ["receiving_officer", "verification_officer"], OfficerPermissions, [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),
        [OfficerNk] = Build(OfficerNk, ["receiving_officer", "verification_officer"], OfficerPermissions, [Seed.UnitNk], [Gddd.Common.V1.CaseType.Transfer]),
        [OfficerTaMortgageOnly] = Build(OfficerTaMortgageOnly, ["verification_officer"], OfficerPermissions, [Seed.UnitTa], [Gddd.Common.V1.CaseType.Mortgage]),
        [LeaderTa] = Build(LeaderTa, ["unit_leader"], [.. OfficerPermissions, "case.approve.dual", "case.bulk_assign"], [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),
        [VerifierLeaderTa] = Build(VerifierLeaderTa, ["verification_officer", "unit_leader"], [.. OfficerPermissions, "case.approve.dual"], [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),
        [OfficerTaAllTypes] = Build(OfficerTaAllTypes, ["receiving_officer", "verification_officer"], [.. OfficerPermissions, "case.register"], [Seed.UnitTa],
            [Gddd.Common.V1.CaseType.Transfer, Gddd.Common.V1.CaseType.Gift, Gddd.Common.V1.CaseType.Inheritance, Gddd.Common.V1.CaseType.Mortgage, Gddd.Common.V1.CaseType.Lease]),
        [OfficerTaLegacyIdentity] = Build(OfficerTaLegacyIdentity, ["receiving_officer", "verification_officer"], OfficerPermissions, [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer], legacyIdentity: true),

        [FinanceLeaderTa] = Build(FinanceLeaderTa, ["unit_leader"], [.. OfficerPermissions, "case.approve.dual", .. FinancePermissions], [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),
        [FinanceLeaderNk] = Build(FinanceLeaderNk, ["unit_leader"], [.. OfficerPermissions, "case.approve.dual", .. FinancePermissions], [Seed.UnitNk], [Gddd.Common.V1.CaseType.Transfer]),
        [EscrowReaderTa] = Build(EscrowReaderTa, ["verification_officer"], [.. OfficerPermissions, "escrow.read", "treasury.reconcile.read"], [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),

        // Quản trị hệ thống: toàn thành phố nhưng không có case.list, không đọc nội dung hồ sơ (ràng buộc 9).
        [SystemAdmin] = Build(SystemAdmin, ["system_admin"], ["officer.manage", "system_setting.update"], [], [], cityWide: true, content: false),
        [SettingsAdmin] = Build(SettingsAdmin, ["system_admin"], ["officer.manage", .. ConfigPermissions], [], [], cityWide: true, content: false),
        [SettingsLeader] = Build(SettingsLeader, ["unit_leader"], ["config.business_rule"], [], [], cityWide: true, content: false),

        // Task T4.5: khiếu nại, tố cáo.
        [ComplaintLeaderTa] = Build(ComplaintLeaderTa, ["unit_leader"], ["case.list", "case.read", "complaint.handle", "complaint.view_protected", "audit.read"], [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),
        [ComplaintVerifierTa] = Build(ComplaintVerifierTa, ["verification_officer"], ["case.list", "case.read", "complaint.handle"], [Seed.UnitTa], [Gddd.Common.V1.CaseType.Transfer]),
        [ComplaintVerifierNk] = Build(ComplaintVerifierNk, ["verification_officer"], ["case.list", "case.read", "complaint.handle"], [Seed.UnitNk], [Gddd.Common.V1.CaseType.Transfer]),
        [ComplaintCityLeader] = Build(ComplaintCityLeader, ["unit_leader"], ["case.list", "case.read", "complaint.handle"], [], [Gddd.Common.V1.CaseType.Transfer], cityWide: true),
    };

    public GetOfficerAccessContextResponse Get(Guid officerId) => _officers[officerId];

    public ConcurrentDictionary<string, bool> RevokedSids { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<(string ExternalId, string? Sid)> Lookups { get; } = new();

    public static string ExternalId(Guid officerId) => "external-" + officerId.ToString("N");

    public Task<OfficerAccessLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken)
    {
        Lookups.Enqueue((externalId, sid));
        var match = _officers.Values.FirstOrDefault(o => ExternalId(Guid.Parse(o.OfficerId)) == externalId);
        return Task.FromResult(match is null ? null : new OfficerAccessLookup(match, sid is null ? null : !RevokedSids.ContainsKey(sid)));
    }

    public Task<OfficerAccessLookup?> GetByOfficerIdAsync(Guid officerId, CancellationToken cancellationToken) =>
        Task.FromResult(_officers.TryGetValue(officerId, out var match) ? new OfficerAccessLookup(match, null) : null);

    public Task<bool> IsAllowedAsync(Guid officerId, string permissionCode, string adminUnitCode, CaseType caseType, CancellationToken cancellationToken) =>
        Task.FromResult(_officers.TryGetValue(officerId, out var o)
            && o.PermissionCodes.Contains(permissionCode)
            && (o.IsCityWide || o.EffectiveAdminUnitCodes.Contains(adminUnitCode)));

    private static GetOfficerAccessContextResponse Build(
        Guid id, string[] roles, string[] permissions, string[] units, Gddd.Common.V1.CaseType[] caseTypes, bool cityWide = false, bool content = true, bool legacyIdentity = false)
    {
        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = id.ToString("D"),
            AccountStatus = AccountStatus.Active,
            IsCityWide = cityWide,
            CanViewCaseContent = content,
        };
        foreach (var role in roles)
        {
            var item = new OfficerRole { RoleCode = role };
            if (!legacyIdentity)
            {
                item.PermissionCodes.AddRange(RolePermissions[role].Where(permissions.Contains));
            }

            response.Roles.Add(item);
        }

        response.PermissionCodes.AddRange(permissions);
        response.EffectiveAdminUnitCodes.AddRange(units);
        response.AssignedCaseTypes.AddRange(caseTypes);
        return response;
    }
}

/// <summary>
/// Giả lập identity-service ResolveCitizenBySubject: vneid_subject_id là "vneid-" + mã công dân dạng N (DỮ LIỆU GIẢ LẬP).
/// Công dân trong <see cref="Unknown"/> chưa có tài khoản, trong <see cref="Locked"/> bị khoá.
/// </summary>
public sealed class FakeCitizens : ICitizenDirectory
{
    public ConcurrentDictionary<Guid, bool> Unknown { get; } = new();

    public ConcurrentDictionary<Guid, bool> Locked { get; } = new();

    /// <summary>citizen.represented_organization_id trả ở ResolveCitizenBySubject (docs/06 AC-060, task T2.C11).</summary>
    public ConcurrentDictionary<Guid, Guid> RepresentedOrganizations { get; } = new();

    public static string Subject(Guid citizenId) => "vneid-" + citizenId.ToString("N");

    public Task<CitizenLookup?> ResolveAsync(string vneidSubjectId, CancellationToken cancellationToken)
    {
        if (!vneidSubjectId.StartsWith("vneid-", StringComparison.Ordinal) || !Guid.TryParseExact(vneidSubjectId[6..], "N", out var id) || Unknown.ContainsKey(id))
        {
            return Task.FromResult<CitizenLookup?>(null);
        }

        Guid? organization = RepresentedOrganizations.TryGetValue(id, out var org) ? org : null;
        byte[]? hash = NationalIds.TryGetValue(id, out var nationalId) ? HashOf(nationalId) : null;
        // T3.C3: họ tên, số che từ dữ liệu VNeID đã lưu (ResolveCitizenBySubject trường 5, 6). DỮ LIỆU GIẢ LẬP.
        var fullName = NoVneidData.ContainsKey(id) ? null : FullNameOf(id);
        var masked = nationalId is null || NoVneidData.ContainsKey(id) ? null : MaskOf(nationalId);
        return Task.FromResult<CitizenLookup?>(new CitizenLookup(id, !Locked.ContainsKey(id), organization, hash, fullName, masked));
    }

    /// <summary>Công dân mà identity-service giả lập không trả họ tên và số che (bản identity trước T3.C3).</summary>
    public ConcurrentDictionary<Guid, bool> NoVneidData { get; } = new();

    /// <summary>Họ tên giả lập theo mã công dân (DỮ LIỆU GIẢ LẬP).</summary>
    public static string FullNameOf(Guid citizenId) => "Công Dân Giả Lập " + citizenId.ToString("N")[..6].ToUpperInvariant();

    /// <summary>Số che như identity-service (4 số đầu, phần giữa che, 3 số cuối).</summary>
    public static string MaskOf(string nationalId) => nationalId[..4] + "•••••" + nationalId[^3..];

    /// <summary>Số định danh giả lập của công dân (citizen.national_id_hash trả ở ResolveCitizenBySubject, QT-C19).</summary>
    public ConcurrentDictionary<Guid, string> NationalIds { get; } = new();

    /// <summary>Số định danh giả lập 12 chữ số, không trùng giữa các lần gọi (DỮ LIỆU GIẢ LẬP).</summary>
    public static string NewNationalId() => "0929" + Random.Shared.NextInt64(0, 100_000_000).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Băm như NationalIdHasher với muối của ServiceFixture.</summary>
    public static byte[] HashOf(string nationalId) =>
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(nationalId.Trim() + ServiceFixture.NationalIdPepper));
}

/// <summary>
/// Giả lập LandParcelService.SetParcelCaseHold: ghi lại lời gọi thành công. Thửa trong <see cref="FailuresLeft"/> trả
/// INTEGRATION_UNAVAILABLE (như land-parcel-service tạm lỗi) đủ số lần ghi ở đó.
/// </summary>
public sealed class FakeParcelHold : IParcelCaseHold
{
    public ConcurrentQueue<ParcelCaseHoldRequest> Calls { get; } = new();

    public ConcurrentDictionary<Guid, int> FailuresLeft { get; } = new();

    public Task<ParcelTradeStatus?> SetAsync(ParcelCaseHoldRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (FailuresLeft.TryGetValue(request.ParcelId, out var left) && left > 0)
        {
            FailuresLeft[request.ParcelId] = left - 1;
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        Calls.Enqueue(request);
        return Task.FromResult<ParcelTradeStatus?>(request.HasOpenCase ? ParcelTradeStatus.InCase : ParcelTradeStatus.Tradable);
    }
}

/// <summary>Giả lập land-parcel-service: thửa đất, chủ sử dụng, ngăn chặn (DỮ LIỆU GIẢ LẬP).</summary>
public sealed class FakeParcels : IParcelDirectory
{
    private static int _counter;
    private readonly ConcurrentDictionary<Guid, Entry> _byId = new();

    public sealed class Entry
    {
        public required ParcelInfo Info { get; set; }

        public required OwnerInfo Owner { get; init; }

        public ConcurrentBag<RestrictionInfo> Restrictions { get; } = [];
    }

    public Entry Add(string unit, Guid ownerCitizen, string mapSheet, DateOnly? termEndDate = null, string? ownerNationalId = null)
    {
        var n = Interlocked.Increment(ref _counter);
        var id = Guid.CreateVersion7();
        var info = new ParcelInfo(id, $"GL-TX-{n:0000}", mapSheet, (100 + n).ToString(System.Globalization.CultureInfo.InvariantCulture), unit,
            "Đường Giả Lập", "ODT", 100.00m, termEndDate is null ? LandUseTermType.Indefinite : LandUseTermType.FixedTerm, termEndDate, ParcelTradeStatus.Tradable, ParcelSyncStatus.Matched, true,
            [new CertificateInfo(Guid.NewGuid(), $"GL-CERT-{n:0000}", "issued", new DateOnly(2015, 5, 2))]);
        var owner = new OwnerInfo(Guid.NewGuid(), "citizen", "Nguyễn Văn Giả Lập", ownerNationalId is null ? new byte[32] : FakeCitizens.HashOf(ownerNationalId), "0920•••••001", ownerCitizen, null, true, true);
        var entry = new Entry { Info = info, Owner = owner };
        _byId[id] = entry;
        return entry;
    }

    /// <summary>
    /// iLIS cấp Giấy chứng nhận mới cho thửa, vào sàn qua đồng bộ (QT-F15a). Ngày cấp mặc định là hôm nay theo giờ Việt Nam.
    /// </summary>
    public Guid IssueCertificate(Guid parcelId, string status = "issued", DateOnly? issuedDate = null)
    {
        var e = _byId[parcelId];
        var certificate = new CertificateInfo(Guid.NewGuid(), $"GL-CERT-MOI-{Interlocked.Increment(ref _counter):0000}", status,
            issuedDate ?? DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(DateTimeOffset.UtcNow).DateTime));
        e.Info = e.Info with { Certificates = [.. e.Info.Certificates, certificate] };
        return certificate.Id;
    }

    /// <summary>Thửa mà land-parcel-service "không gọi được" (INTEGRATION_UNAVAILABLE) khi đọc chi tiết (task T4.5).</summary>
    public ConcurrentDictionary<Guid, bool> Unavailable { get; } = new();

    public Task<ParcelInfo?> GetParcelAsync(Guid parcelId, CancellationToken cancellationToken) =>
        Unavailable.ContainsKey(parcelId) ? throw new GdddException(ErrorCodes.IntegrationUnavailable) :
        Task.FromResult(_byId.TryGetValue(parcelId, out var e) ? e.Info : null);

    public Task<ParcelInfo?> GetParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken) =>
        Task.FromResult(_byId.Values.FirstOrDefault(e => e.Info.ParcelCode == parcelCode)?.Info);

    public Task<IReadOnlyList<RestrictionInfo>> ListActiveRestrictionsAsync(Guid parcelId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RestrictionInfo>>(_byId.TryGetValue(parcelId, out var e) ? [.. e.Restrictions] : []);

    public Task<IReadOnlyList<OwnerInfo>> ListOwnersAsync(Guid parcelId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OwnerInfo>>(_byId.TryGetValue(parcelId, out var e) ? [e.Owner] : []);

    public Task<AdminUnitInfo?> GetAdminUnitAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult<AdminUnitInfo?>(code switch
        {
            // Dữ liệu nạp trước chk_admin_unit_active_short_code: đơn vị không có short_code (QT-C4a).
            Seed.UnitNoShortCode => new AdminUnitInfo(code, "Phường Giả Lập (giả lập)", null, "ward", null),
            Seed.UnitTa => new AdminUnitInfo(code, "Phường Tân An (giả lập)", "TA", "ward", null),
            Seed.UnitNk => new AdminUnitInfo(code, "Phường Ninh Kiều (giả lập)", "NK", "ward", null),
            _ => null,
        });

    public static RestrictionInfo Restriction(string type, string impact, params VerificationConditionCode[] affects) =>
        new(Guid.NewGuid(), "GL-VB-01", type, "Cơ quan giả lập", null, new DateOnly(2026, 1, 1), null, "active", impact, null, affects, "manual", null);
}

/// <summary>Giả lập pricing-service: giá tham chiếu cố định 2 tỷ đồng (giả lập).</summary>
public sealed class FakePrices : IReferencePriceSource
{
    public static readonly Guid PeriodId = Guid.Parse("0195f100-0000-7000-8000-0000000000b1");

    /// <summary>Thửa chưa khai vùng giá (V3 G-03, L3): pricing-service trả PRICE_REFERENCE_UNAVAILABLE.</summary>
    public ConcurrentDictionary<Guid, bool> Unavailable { get; } = new();

    public Task<ReferencePrice> GetAsync(Guid parcelId, DateOnly effectiveOn, long? declaredPriceVnd, CancellationToken cancellationToken) =>
        Unavailable.ContainsKey(parcelId)
            ? throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.PriceReferenceUnavailable)
            : Task.FromResult(new ReferencePrice(PeriodId, 2_000_000_000, null));
}

/// <summary>Giả lập document-service: một loại giấy tờ bắt buộc; hồ sơ nào có trong <see cref="WithDocuments"/> mới đủ.</summary>
public sealed class FakeDocuments : IDocumentDirectory
{
    public const string RequiredType = "transfer_contract_draft";

    public ConcurrentDictionary<Guid, bool> WithDocuments { get; } = new();

    /// <summary>Danh sách giấy tờ tuỳ biến theo hồ sơ (task T4.34: giấy tờ đã tiêu huỷ có destroyed_at).</summary>
    public ConcurrentDictionary<Guid, IReadOnlyList<CaseDocumentInfo>> CaseDocuments { get; } = new();

    public Task<IReadOnlyList<CaseDocumentInfo>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CaseDocumentInfo>>(CaseDocuments.TryGetValue(caseId, out var documents)
            ? documents
            : WithDocuments.ContainsKey(caseId)
                ? [new CaseDocumentInfo(Guid.NewGuid(), RequiredType, "du-thao.pdf", 1, 1024, "application/pdf", "valid", "pending", null, DateTimeOffset.UtcNow, 1)]
                : []);

    public Task<IReadOnlyList<DocumentTypeInfo>> ListDocumentTypesAsync(CaseType caseType, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentTypeInfo>>([new DocumentTypeInfo(RequiredType, "Dự thảo hợp đồng (giả lập)", true)]);

    /// <summary>Khoá lưu document-service giả lập biết, theo (hồ sơ, khoá).</summary>
    public ConcurrentDictionary<(Guid CaseId, string StorageKey), bool> StoredKeys { get; } = new();

    /// <summary>Hồ sơ mà GetDownloadUrl giả lập không phản hồi.</summary>
    public ConcurrentDictionary<Guid, bool> Unavailable { get; } = new();

    public Task<DocumentDownloadInfo?> GetDownloadUrlAsync(Guid caseId, string storageKey, CancellationToken cancellationToken)
    {
        if (Unavailable.ContainsKey(caseId))
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        return Task.FromResult(StoredKeys.ContainsKey((caseId, storageKey))
            ? new DocumentDownloadInfo("https://document.invalid/gia-lap/" + Uri.EscapeDataString(storageKey), DateTimeOffset.UtcNow.AddMinutes(5), "giay-tiep-nhan.pdf", DateTimeOffset.UtcNow.AddMinutes(-1))
            : null);
    }
}

/// <summary>
/// Giả lập identity-service ListOfficersForAssignment, ResolveRegistryBranch (DỮ LIỆU GIẢ LẬP): phường Tân An có chi
/// nhánh giả lập, phường Ninh Kiều chưa gán chi nhánh.
/// </summary>
public sealed class FakeOfficerDirectory : IOfficerDirectory
{
    public static readonly Guid BranchId = Guid.Parse("0195f100-0000-7000-8000-0000000000c1");

    public ConcurrentQueue<(string RoleCode, string AdminUnitCode, CaseType CaseType)> Calls { get; } = new();

    public Task<IReadOnlyList<OfficerNameInfo>> ListForAssignmentAsync(string roleCode, string adminUnitCode, CaseType caseType, CancellationToken cancellationToken)
    {
        Calls.Enqueue((roleCode, adminUnitCode, caseType));
        IReadOnlyList<OfficerNameInfo> list = adminUnitCode == Seed.UnitTa && caseType == CaseType.Transfer
            ? [new OfficerNameInfo(FakeOfficerAccess.OfficerTa, "Cán bộ Giả Lập A", "Chi nhánh giả lập", BranchId),
               new OfficerNameInfo(FakeOfficerAccess.LeaderTa, "Lãnh đạo Giả Lập", "Chi nhánh giả lập", BranchId)]
            : [];
        return Task.FromResult(list);
    }

    public Task<RegistryBranchInfo?> ResolveRegistryBranchAsync(string adminUnitCode, CancellationToken cancellationToken) =>
        Task.FromResult(adminUnitCode == Seed.UnitTa ? new RegistryBranchInfo(BranchId, "GL-I", "Chi nhánh giả lập khu vực I", null) : null);

    /// <summary>Họ tên giả lập cho nhãn actor_label (QT-AA1); cán bộ không có trong danh sách thì null (ghi tên vai trò).</summary>
    public Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken) =>
        Task.FromResult(officerId == FakeOfficerAccess.OfficerTa ? "Cán bộ Giả Lập A"
            : officerId == FakeOfficerAccess.LeaderTa ? "Lãnh đạo Giả Lập" : null);

    public Task<IReadOnlyDictionary<Guid, string>> GetOfficerNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var id in officerIds)
        {
            var name = id == FakeOfficerAccess.OfficerTa ? "Cán bộ Giả Lập A" : id == FakeOfficerAccess.LeaderTa ? "Lãnh đạo Giả Lập" : null;
            if (name is not null)
            {
                result[id] = name;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, string>>(result);
    }
}

/// <summary>
/// Giả lập blockchain-service: mặc định chưa ghi mốc (không bao giờ trả mã giả); bản ghi trong <see cref="Confirmed"/> trả
/// trạng thái confirmed với mã xác minh giả lập. Ghi lại mọi lời hỏi.
/// </summary>
public sealed class FakeAnchors : IAnchorStatusSource
{
    public ConcurrentDictionary<(string RecordType, Guid RecordId), AnchorStatusInfo> Confirmed { get; } = new();

    public ConcurrentQueue<(string RecordType, Guid RecordId)> Calls { get; } = new();

    public Task<AnchorStatusInfo?> GetAsync(string ledgerRecordType, Guid recordId, CancellationToken cancellationToken)
    {
        Calls.Enqueue((ledgerRecordType, recordId));
        return Task.FromResult(Confirmed.TryGetValue((ledgerRecordType, recordId), out var a) ? a : null);
    }
}

/// <summary>Thu sự kiện relay outbox đẩy ra (thay Kafka).</summary>
public sealed class FakeEventPublisher : IEventPublisher
{
    public ConcurrentQueue<OutboundEvent> Published { get; } = new();

    public Task PublishAsync(OutboundEvent message, CancellationToken cancellationToken)
    {
        Published.Enqueue(message);
        return Task.CompletedTask;
    }

    public IEnumerable<OutboundEvent> For(string eventName) =>
        Published.Where(e => e.Headers.TryGetValue(EventEnvelope.EventNameHeader, out var n) && n == eventName);
}

/// <summary>
/// Giả lập document-service VerifySignature (task T2.6f): signature_id bắt đầu <see cref="InvalidPrefix"/> trả valid = false
/// (certificate_revoked), bắt đầu <see cref="UnavailablePrefix"/> thì không kiểm được (INTEGRATION_UNAVAILABLE), còn lại hợp lệ.
/// Ghi lại mọi lời gọi để kiểm đối tượng được ký và người ký.
/// </summary>
public sealed class FakeSignatures : ISignatureVerifier
{
    public const string InvalidPrefix = "sig-invalid-";
    public const string UnavailablePrefix = "sig-unavailable-";

    public ConcurrentQueue<(SignedRequest Signature, Signer Signer, Gddd.Signing.SignedAction Action)> Calls { get; } = new();

    public (SignedRequest Signature, Signer Signer, Gddd.Signing.SignedAction Action) Last(string signatureId) =>
        Calls.Last(c => c.Signature.SignatureId == signatureId);

    public Task<SignatureCheck> VerifyAsync(SignedRequest signature, Signer signer, Gddd.Signing.SignedAction action, CancellationToken cancellationToken)
    {
        Calls.Enqueue((signature, signer, action));
        if (signature.SignatureId.StartsWith(UnavailablePrefix, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        return Task.FromResult(signature.SignatureId.StartsWith(InvalidPrefix, StringComparison.Ordinal)
            ? new SignatureCheck(false, "certificate_revoked")
            : new SignatureCheck(true, null));
    }
}

/// <summary>Giả lập trạng thái lớp sổ cái (GET /admin/ledger/status của blockchain-service), mặc định không đọc được.</summary>
public sealed class FakeLedgerStatus : ILedgerStatusSource
{
    public ConcurrentDictionary<string, LedgerLayerStatus> Layers { get; } = new(StringComparer.Ordinal);

    public Task<LedgerLayerStatus?> GetAsync(string network, CancellationToken cancellationToken) =>
        Task.FromResult(Layers.TryGetValue(network, out var s) ? s : null);
}

/// <summary>Uỷ quyền công dân giả (thay identity-service AccessService.GetDelegation/CheckDelegation).</summary>
public sealed class FakeDelegations : IDelegationDirectory
{
    public ConcurrentDictionary<Guid, DelegationDetails> Items { get; } = new();

    public void Add(DelegationDetails details) => Items[details.Id] = details;

    public Task<DelegationDetails?> GetAsync(Guid delegationId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.TryGetValue(delegationId, out var found) ? found : null);

    public Task<DelegationCheck> CheckAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, CancellationToken cancellationToken)
    {
        var match = Items.Values.FirstOrDefault(d =>
            d.PrincipalCitizenId == principalCitizenId && d.AgentCitizenId == agentCitizenId
            && d.Status == "active" && d.ScopeActions.Contains(action, StringComparer.Ordinal)
            && (parcelId is null || d.ScopeParcelId is null || d.ScopeParcelId == parcelId));
        return Task.FromResult(match is null ? new DelegationCheck(false, null) : new DelegationCheck(true, match.Id));
    }
}
