using Gddd.Errors;

namespace LandParcel.Domain;

/// <summary>Giá trị có hoặc không có trong thân PATCH (vắng khác với đặt null). default là vắng.</summary>
/// <typeparam name="T">Kiểu giá trị.</typeparam>
/// <param name="IsSet">Thân yêu cầu có trường này.</param>
/// <param name="Value">Giá trị (có thể null khi trường cho phép).</param>
public readonly record struct PatchValue<T>(bool IsSet, T Value);

/// <summary>Dựng <see cref="PatchValue{T}"/>.</summary>
public static class PatchValue
{
    /// <summary>Trường có giá trị <paramref name="value"/>.</summary>
    public static PatchValue<T> Of<T>(T value) => new(true, value);
}

/// <summary>Nội dung một văn bản ngăn chặn nhập tay (POST /admin/restrictions), đã đọc kiểu.</summary>
/// <param name="DocumentNo">document_no.</param>
/// <param name="RestrictionType">restriction_type.</param>
/// <param name="IssuingAuthority">issuing_authority.</param>
/// <param name="IssuedDate">issued_date.</param>
/// <param name="EffectiveFrom">effective_from.</param>
/// <param name="EffectiveTo">effective_to.</param>
/// <param name="EffectiveToNote">effective_to_note.</param>
/// <param name="Impact">impact.</param>
/// <param name="AffectedAreaM2">affected_area_m2.</param>
/// <param name="AffectsCondition">affects_condition.</param>
/// <param name="Source">source.</param>
public sealed record ManualRestrictionInput(
    string DocumentNo,
    RestrictionType RestrictionType,
    string IssuingAuthority,
    DateOnly? IssuedDate,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string? EffectiveToNote,
    RestrictionImpact Impact,
    decimal? AffectedAreaM2,
    IReadOnlyList<VerificationConditionCode> AffectsCondition,
    RestrictionSource Source);

/// <summary>Thay đổi nội dung văn bản (PATCH /admin/restrictions/{id}); trường vắng thì giữ nguyên.</summary>
public sealed record RestrictionEdit
{
    /// <summary>document_no.</summary>
    public PatchValue<string> DocumentNo { get; init; }

    /// <summary>restriction_type.</summary>
    public PatchValue<RestrictionType> RestrictionType { get; init; }

    /// <summary>issuing_authority.</summary>
    public PatchValue<string> IssuingAuthority { get; init; }

    /// <summary>issued_date.</summary>
    public PatchValue<DateOnly?> IssuedDate { get; init; }

    /// <summary>effective_from.</summary>
    public PatchValue<DateOnly> EffectiveFrom { get; init; }

    /// <summary>effective_to.</summary>
    public PatchValue<DateOnly?> EffectiveTo { get; init; }

    /// <summary>effective_to_note.</summary>
    public PatchValue<string?> EffectiveToNote { get; init; }

    /// <summary>impact.</summary>
    public PatchValue<RestrictionImpact> Impact { get; init; }

    /// <summary>affected_area_m2.</summary>
    public PatchValue<decimal?> AffectedAreaM2 { get; init; }

    /// <summary>affects_condition.</summary>
    public PatchValue<IReadOnlyList<VerificationConditionCode>> AffectsCondition { get; init; }

    /// <summary>Không có trường nội dung nào.</summary>
    public bool IsEmpty =>
        !DocumentNo.IsSet && !RestrictionType.IsSet && !IssuingAuthority.IsSet && !IssuedDate.IsSet && !EffectiveFrom.IsSet
        && !EffectiveTo.IsSet && !EffectiveToNote.IsSet && !Impact.IsSet && !AffectedAreaM2.IsSet && !AffectsCondition.IsSet;
}

/// <summary>Đổi trạng thái theo hiệu lực (tác vụ nền, BR-033, BR-034).</summary>
public enum RestrictionExpiryTransition
{
    /// <summary>Không đổi.</summary>
    None,

    /// <summary>active thành expiring: sắp hết hiệu lực.</summary>
    BecameExpiring,

    /// <summary>active hoặc expiring thành expired: hết hiệu lực, KHÔNG tự gỡ chặn.</summary>
    BecameExpired,
}

/// <summary>
/// Quyết định của cán bộ trên văn bản ngăn chặn và hạn chế quyền (M-06, docs/01 mục 9, docs/04 mục 3.8).
/// Hết hiệu lực không tự gỡ chặn (BR-033, docs/05 mục 5.11 nguyên tắc 5); gỡ chặn chỉ qua <see cref="Release"/>.
/// </summary>
public sealed partial class ParcelRestriction
{
    /// <summary>Độ dài tối thiểu của ghi chú gỡ chặn (contracts/openapi release_note minLength).</summary>
    public const int MinReleaseNoteLength = 10;

    /// <summary>
    /// Ba nguồn nhập tay (chk_restriction_manual_entry): bắt buộc người nhập và bản scan (QT-R2, BR-036).
    /// </summary>
    public static IReadOnlySet<RestrictionSource> ManualSources { get; } =
        new HashSet<RestrictionSource> { RestrictionSource.CourtManual, RestrictionSource.BankManual, RestrictionSource.OfficerManual };

    /// <summary>parcel_restriction.scanned_document_key.</summary>
    public string? ScannedDocumentKey { get; private set; }

    /// <summary>parcel_restriction.created_at (mặc định của db).</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Nguồn nhập tay.</summary>
    public bool IsManual => ManualSources.Contains(Source);

    /// <summary>Chặn toàn bộ giao dịch khi đang hiệu lực (QT-R1).</summary>
    public bool IsBlockingInForce => IsInForce && Impact == RestrictionImpact.BlockAll;

    /// <summary>
    /// Văn bản chặn toàn bộ chưa được cán bộ xác nhận gỡ: đang hiệu lực, đã hết hiệu lực (BR-033: không tự gỡ)
    /// hoặc chờ cán bộ rà (pending_review: iLIS không còn ghi nhận, không tự gỡ). Thửa chỉ trở lại giao dịch
    /// được khi không còn văn bản nào như vậy.
    /// </summary>
    public bool HoldsRestriction => Impact == RestrictionImpact.BlockAll && Status is not RestrictionStatus.Released;

    /// <summary>
    /// Ghi nhận văn bản nhập tay (POST /admin/restrictions). Chỉ nhận ba nguồn nhập tay: nguồn tự động
    /// (ilis_sync, enforcement_agency, planning_db) vào qua đầu nối, không qua màn nhập.
    /// CẦN CHỐT: T2.7-MANUAL-SOURCES — có cho cán bộ nhập tay văn bản nguồn enforcement_agency, planning_db
    /// khi đầu nối lỗi không. Mặc định không.
    /// </summary>
    public static ParcelRestriction CreateManual(
        Guid id,
        Guid parcelId,
        decimal parcelAreaM2,
        ManualRestrictionInput input,
        Guid enteredBy,
        string? scannedDocumentKey,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new List<ErrorDetail>();
        var documentNo = Required(input.DocumentNo, "document_no", errors);
        var authority = Required(input.IssuingAuthority, "issuing_authority", errors);
        if (!ManualSources.Contains(input.Source))
        {
            errors.Add(new ErrorDetail("source", "not_manual_source"));
        }
        else if (string.IsNullOrWhiteSpace(scannedDocumentKey))
        {
            errors.Add(new ErrorDetail("scanned_file", "required_for_manual_source"));
        }

        ValidateContent(input.EffectiveFrom, input.EffectiveTo, input.Impact, input.AffectedAreaM2, input.AffectsCondition, parcelAreaM2, errors);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var restriction = new ParcelRestriction
        {
            Id = id,
            ParcelId = parcelId,
            DocumentNo = documentNo,
            RestrictionType = input.RestrictionType,
            IssuingAuthority = authority,
            IssuedDate = input.IssuedDate,
            EffectiveFrom = input.EffectiveFrom,
            EffectiveTo = input.EffectiveTo,
            EffectiveToNote = Trimmed(input.EffectiveToNote),
            Impact = input.Impact,
            AffectedAreaM2 = input.AffectedAreaM2 is { } a ? decimal.Round(a, 2) : null,
            AffectsCondition = [.. input.AffectsCondition],
            Source = input.Source,
            EnteredBy = enteredBy,
            ScannedDocumentKey = scannedDocumentKey,
            Version = 1,
        };
        restriction.Status = StatusByDates(restriction.EffectiveTo, today, RestrictionStatus.Active);
        return restriction;
    }

    /// <summary>
    /// Gắn khoá lưu bản scan do kho tệp trả về (document-service StoreRestrictionScan) vào văn bản nhập tay vừa
    /// dựng, trước khi ghi CSDL.
    /// </summary>
    public void AttachScannedDocument(string scannedDocumentKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scannedDocumentKey);
        if (!IsManual || Version != 1)
        {
            throw new InvalidOperationException("Chỉ gắn bản scan cho văn bản nhập tay vừa ghi nhận.");
        }

        ScannedDocumentKey = scannedDocumentKey;
    }

    /// <summary>
    /// Cán bộ xác nhận gỡ chặn (POST /admin/restrictions/{id}/release). Nhận văn bản đang hiệu lực, đã hết
    /// hiệu lực hoặc chờ rà; văn bản đã gỡ thì 422 RESTRICTION_INVALID_TRANSITION (QT-R6).
    /// </summary>
    /// <returns>Trạng thái trước khi gỡ.</returns>
    public RestrictionStatus Release(Guid officerId, string releaseNote, DateTimeOffset at)
    {
        if (Status == RestrictionStatus.Released)
        {
            throw new GdddException(ErrorCodes.RestrictionInvalidTransition, "Văn bản đã được gỡ chặn trước đó.",
                details: [new ErrorDetail("status", "already_released")]);
        }

        var note = releaseNote?.Trim() ?? string.Empty;
        if (note.Length < MinReleaseNoteLength)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("release_note", "min_length_10")]);
        }

        var previous = Status;
        Status = RestrictionStatus.Released;
        ReleasedBy = officerId;
        ReleasedAt = at;
        ReleaseNote = note;
        Version++;
        return previous;
    }

    /// <summary>
    /// Cán bộ rà mục pending_review (iLIS không còn ghi nhận văn bản do đồng bộ tạo) và xác nhận văn bản vẫn
    /// hiệu lực: trở lại active, hoặc expired nếu đã quá effective_to. Muốn gỡ thì dùng <see cref="Release"/>.
    /// </summary>
    public void ConfirmStillInForce(DateOnly today, DateTimeOffset at)
    {
        if (Status != RestrictionStatus.PendingReview)
        {
            throw new GdddException(ErrorCodes.RestrictionInvalidTransition, "Chỉ xác nhận lại được văn bản đang chờ cán bộ rà.",
                details: [new ErrorDetail("status", "only_from_pending_review")]);
        }

        Status = StatusByDates(EffectiveTo, today, RestrictionStatus.Active);
        LastCheckedAt = at;
        Version++;
    }

    /// <summary>
    /// Sửa nội dung văn bản nhập tay (PATCH). Trường gửi lên trùng giá trị đang lưu thì không tính là sửa (cho
    /// phép gửi lại nguyên đối tượng). Văn bản đồng bộ từ iLIS không sửa được (iLIS là nguồn gốc, ràng buộc
    /// 3); văn bản đã gỡ không sửa được. Trạng thái tính lại theo ngày hiệu lực, trừ pending_review.
    /// </summary>
    /// <returns>Tên cột đã đổi.</returns>
    public IReadOnlyList<string> Edit(RestrictionEdit edit, decimal parcelAreaM2, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var errors = new List<ErrorDetail>();
        var documentNo = edit.DocumentNo.IsSet ? Required(edit.DocumentNo.Value, "document_no", errors) : DocumentNo;
        var authority = edit.IssuingAuthority.IsSet ? Required(edit.IssuingAuthority.Value, "issuing_authority", errors) : IssuingAuthority;
        var type = edit.RestrictionType.IsSet ? edit.RestrictionType.Value : RestrictionType;
        var issued = edit.IssuedDate.IsSet ? edit.IssuedDate.Value : IssuedDate;
        var from = edit.EffectiveFrom.IsSet ? edit.EffectiveFrom.Value : EffectiveFrom;
        var to = edit.EffectiveTo.IsSet ? edit.EffectiveTo.Value : EffectiveTo;
        var note = edit.EffectiveToNote.IsSet ? Trimmed(edit.EffectiveToNote.Value) : EffectiveToNote;
        var impact = edit.Impact.IsSet ? edit.Impact.Value : Impact;
        var area = edit.AffectedAreaM2.IsSet ? edit.AffectedAreaM2.Value is { } a ? decimal.Round(a, 2) : null : AffectedAreaM2;
        IReadOnlyList<VerificationConditionCode> conditions = edit.AffectsCondition.IsSet ? edit.AffectsCondition.Value ?? [] : AffectsCondition;

        var changed = new List<string>();
        Diff(DocumentNo, documentNo, "document_no", changed);
        Diff(IssuingAuthority, authority, "issuing_authority", changed);
        Diff(RestrictionType, type, "restriction_type", changed);
        Diff(IssuedDate, issued, "issued_date", changed);
        Diff(EffectiveFrom, from, "effective_from", changed);
        Diff(EffectiveTo, to, "effective_to", changed);
        Diff(EffectiveToNote, note, "effective_to_note", changed);
        Diff(Impact, impact, "impact", changed);
        Diff(AffectedAreaM2, area, "affected_area_m2", changed);
        if (!AffectsCondition.SequenceEqual(conditions))
        {
            changed.Add("affects_condition");
        }

        if (changed.Count == 0)
        {
            return [];
        }

        if (Source == RestrictionSource.IlisSync)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, "Văn bản đồng bộ từ hệ thống đăng ký đất đai không sửa trên sàn.",
                details: [new ErrorDetail("source", "ilis_sync_read_only")]);
        }

        if (Status == RestrictionStatus.Released)
        {
            throw new GdddException(ErrorCodes.RestrictionInvalidTransition, "Văn bản đã gỡ chặn không sửa được.",
                details: [new ErrorDetail("status", "released_read_only")]);
        }

        ValidateContent(from, to, impact, area, conditions, parcelAreaM2, errors);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        DocumentNo = documentNo;
        IssuingAuthority = authority;
        RestrictionType = type;
        IssuedDate = issued;
        EffectiveFrom = from;
        EffectiveTo = to;
        EffectiveToNote = note;
        Impact = impact;
        AffectedAreaM2 = area;
        AffectsCondition = [.. conditions];
        if (Status is RestrictionStatus.Active or RestrictionStatus.Expiring or RestrictionStatus.Expired)
        {
            var status = StatusByDates(EffectiveTo, today, RestrictionStatus.Active);
            if (status != Status)
            {
                Status = status;
                changed.Add("status");
            }
        }

        Version++;
        return changed;
    }

    /// <summary>
    /// Tác vụ nền theo ngày: active sắp hết hiệu lực trong <paramref name="warningDays"/> ngày thành expiring
    /// (BR-034), quá effective_to thành expired (BR-033). Không đổi pending_review, released; không gỡ chặn.
    /// </summary>
    public RestrictionExpiryTransition RefreshExpiry(DateOnly today, int warningDays)
    {
        if (!IsInForce || EffectiveTo is not { } end)
        {
            return RestrictionExpiryTransition.None;
        }

        if (end < today)
        {
            Status = RestrictionStatus.Expired;
            Version++;
            return RestrictionExpiryTransition.BecameExpired;
        }

        if (Status == RestrictionStatus.Active && end <= today.AddDays(warningDays))
        {
            Status = RestrictionStatus.Expiring;
            Version++;
            return RestrictionExpiryTransition.BecameExpiring;
        }

        return RestrictionExpiryTransition.None;
    }

    // Văn bản đã quá effective_to khi ghi nhận thì expired ngay (chưa từng chặn), còn lại giữ trạng thái chỉ định.
    private static RestrictionStatus StatusByDates(DateOnly? effectiveTo, DateOnly today, RestrictionStatus inForce) =>
        effectiveTo is { } end && end < today ? RestrictionStatus.Expired : inForce;

    private static void ValidateContent(
        DateOnly from,
        DateOnly? to,
        RestrictionImpact impact,
        decimal? area,
        IReadOnlyList<VerificationConditionCode> conditions,
        decimal parcelAreaM2,
        List<ErrorDetail> errors)
    {
        if (to is { } end && end < from)
        {
            errors.Add(new ErrorDetail("effective_to", "before_effective_from"));
        }

        if (impact == RestrictionImpact.PartialLimit && area is null)
        {
            errors.Add(new ErrorDetail("affected_area_m2", "required_for_partial_limit"));
        }

        // BR-084: phần bị ràng buộc không vượt diện tích thửa.
        if (area is { } a && (a <= 0 || a > parcelAreaM2))
        {
            errors.Add(new ErrorDetail("affected_area_m2", "must_be_positive_and_within_parcel_area"));
        }

        // contracts/openapi RestrictionCreateRequest.affects_condition minItems 1. Bốn giá trị đúng bốn khoản Điều 55.
        if (conditions.Count == 0)
        {
            errors.Add(new ErrorDetail("affects_condition", "required"));
        }
        else if (conditions.Distinct().Count() != conditions.Count)
        {
            errors.Add(new ErrorDetail("affects_condition", "duplicate_value"));
        }
    }

    private static string Required(string? value, string field, List<ErrorDetail> errors)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            errors.Add(new ErrorDetail(field, "required"));
        }

        return text;
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Diff<T>(T current, T value, string field, List<string> changed)
    {
        if (!EqualityComparer<T>.Default.Equals(current, value))
        {
            changed.Add(field);
        }
    }
}

/// <summary>Kết quả tính lại trade_status theo văn bản ngăn chặn.</summary>
/// <param name="Changed">Có đổi.</param>
/// <param name="Previous">trade_status trước.</param>
/// <param name="Current">trade_status sau.</param>
public sealed record TradeStatusChange(bool Changed, ParcelTradeStatus Previous, ParcelTradeStatus Current)
{
    /// <summary>Không đổi.</summary>
    public static TradeStatusChange None(ParcelTradeStatus current) => new(false, current, current);
}

/// <summary>Trạng thái giao dịch của thửa theo văn bản ngăn chặn (docs/01 mục 5).</summary>
public sealed partial class Parcel
{
    /// <summary>
    /// Tính lại trade_status sau một quyết định trên văn bản ngăn chặn. Thứ tự ưu tiên của docs/01 mục 5:
    /// not_digitized &gt; restricted &gt; locked &gt; in_case &gt; tradable.
    /// <list type="bullet">
    /// <item>Có văn bản chặn toàn bộ đang hiệu lực: restricted (QT-R1, BR-030).</item>
    /// <item>Đang restricted và không còn văn bản chặn toàn bộ nào chưa gỡ (kể cả expired, pending_review:
    /// BR-033, docs/05 mục 5.11 nguyên tắc 5): mở lại; còn lệch dữ liệu iLIS thì locked, không thì tradable
    /// (docs/04 mục 3.8 release).</item>
    /// </list>
    /// Theo docs/04 QT-R8: land-parcel-service không đọc hồ sơ mở (ADR-001) nên mở lại về tradable;
    /// transaction-service gọi SetParcelCaseHold để đặt lại in_case nếu thửa còn hồ sơ mở.
    /// </summary>
    public TradeStatusChange RefreshRestrictionStatus(IEnumerable<ParcelRestriction> restrictions)
    {
        ArgumentNullException.ThrowIfNull(restrictions);
        var list = restrictions.ToList();
        var previous = TradeStatus;
        if (TradeStatus == ParcelTradeStatus.NotDigitized)
        {
            return TradeStatusChange.None(previous);
        }

        var blocking = list.Where(r => r.IsBlockingInForce).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
        if (blocking is not null)
        {
            if (TradeStatus == ParcelTradeStatus.Restricted)
            {
                return TradeStatusChange.None(previous);
            }

            TradeStatus = ParcelTradeStatus.Restricted;
            TradeStatusReason = ParcelRestriction.ReasonText(blocking.RestrictionType);
            Version++;
            return new TradeStatusChange(true, previous, TradeStatus);
        }

        if (TradeStatus != ParcelTradeStatus.Restricted || list.Any(r => r.HoldsRestriction))
        {
            return TradeStatusChange.None(previous);
        }

        if (ParcelLockPolicy.TryGetErrorCode(SyncStatus, out var code))
        {
            TradeStatus = ParcelTradeStatus.Locked;
            TradeStatusReason = ParcelLockPolicy.ReasonText(code);
        }
        else
        {
            TradeStatus = ParcelTradeStatus.Tradable;
            TradeStatusReason = null;
        }

        Version++;
        return new TradeStatusChange(true, previous, TradeStatus);
    }
}
