using Gddd.Errors;

namespace LandParcel.Domain;

/// <summary>
/// Cập nhật bản sao đọc từ ảnh dữ liệu iLIS (sự kiện ilis.parcel_snapshot_synced). iLIS là nguồn gốc
/// (CLAUDE.md ràng buộc 3, docs/05 mục 5.11): chỉ sao giá trị vào bản sao, không ghi ngược, không tự
/// hoà giải lệch (lệch do integration-gateway đưa vào hàng đợi lỗi, sync.error_queued).
/// </summary>
public sealed partial class Parcel
{
    /// <summary>Tên trường đã đổi theo tên cột db (payload.changed_fields của parcel.synced).</summary>
    public static class Fields
    {
        /// <summary>ilis_parcel_id</summary>
        public const string IlisParcelId = "ilis_parcel_id";

        /// <summary>map_sheet_no</summary>
        public const string MapSheetNo = "map_sheet_no";

        /// <summary>parcel_no</summary>
        public const string ParcelNo = "parcel_no";

        /// <summary>address_text</summary>
        public const string AddressText = "address_text";

        /// <summary>area_m2_cadastral</summary>
        public const string AreaM2Cadastral = "area_m2_cadastral";

        /// <summary>land_type_code</summary>
        public const string LandTypeCode = "land_type_code";

        /// <summary>term_type</summary>
        public const string TermType = "term_type";

        /// <summary>term_end_date</summary>
        public const string TermEndDate = "term_end_date";

        /// <summary>sync_status</summary>
        public const string SyncStatus = "sync_status";

        /// <summary>synced_at</summary>
        public const string SyncedAt = "synced_at";

        /// <summary>source_updated_at</summary>
        public const string SourceUpdatedAt = "source_updated_at";

        /// <summary>trade_status</summary>
        public const string TradeStatus = "trade_status";

        /// <summary>Bảng certificate.</summary>
        public const string Certificates = "certificates";

        /// <summary>Bảng parcel_owner.</summary>
        public const string Owners = "owners";

        /// <summary>Bảng parcel_restriction.</summary>
        public const string Restrictions = "restrictions";
    }

    /// <summary>
    /// Ảnh dữ liệu cũ hơn bản sao: source_updated_at của ảnh trước giá trị đang lưu (docs/05 mục 5.11
    /// nguyên tắc 4). Một trong hai vắng (CC-08) thì không so được, không suy đoán thứ tự, không lấy
    /// synced_at thay: coi là không cũ hơn.
    /// </summary>
    public bool IsOlderThanReplica(DateTimeOffset? sourceUpdatedAt) =>
        sourceUpdatedAt is { } incoming && SourceUpdatedAt is { } stored && incoming < stored;

    /// <summary>
    /// Sao thuộc tính thửa từ ảnh dữ liệu iLIS. Không đổi admin_unit_code (sàn xác định qua
    /// admin_unit_mapping, docs/03 mục 4.1), trade_status (sàn tính) hay sync_status đang báo lệch
    /// (chỉ cán bộ đóng lỗi mới mở lại). Diện tích của ảnh dữ liệu vào area_m2_cadastral, không vào
    /// area_m2 (contracts/events ilis.parcel_snapshot_synced payload.parcel.area_m2, task T2.C1).
    /// source_updated_at ghi đúng giá trị của ảnh, kể cả null khi iLIS không trả (CC-08).
    /// CẦN CHỐT: T2.C1-DIGITIZED-TRADABLE (CC-145) — thửa not_digitized không tự chuyển tradable khi
    /// ảnh dữ liệu đồng bộ khớp; giữ nguyên tới khi chủ đầu tư chọn cách chuyển.
    /// </summary>
    /// <returns>Tên trường đã đổi.</returns>
    public IReadOnlyList<string> ApplyIlisData(
        string ilisParcelId,
        string mapSheetNo,
        string parcelNo,
        string? addressText,
        decimal areaM2Cadastral,
        string landTypeCode,
        LandUseTermType termType,
        DateOnly? termEndDate,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset fetchedAt)
    {
        if (areaM2Cadastral <= 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("area_m2", "must_be_positive")]);
        }

        if (termType == LandUseTermType.FixedTerm && termEndDate is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("term_end_date", "required_for_fixed_term")]);
        }

        if (IlisParcelId is not null && !string.Equals(IlisParcelId, ilisParcelId, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("ilis_parcel_id", "differs_from_replica")]);
        }

        var changed = new List<string>();
        var area = decimal.Round(areaM2Cadastral, 2);
        Set(IlisParcelId, ilisParcelId, v => IlisParcelId = v, Fields.IlisParcelId, changed);
        Set(MapSheetNo, mapSheetNo, v => MapSheetNo = v, Fields.MapSheetNo, changed);
        Set(ParcelNo, parcelNo, v => ParcelNo = v, Fields.ParcelNo, changed);
        Set(AddressText, addressText, v => AddressText = v, Fields.AddressText, changed);
        Set(LandTypeCode, landTypeCode, v => LandTypeCode = v, Fields.LandTypeCode, changed);
        if (AreaM2Cadastral != area)
        {
            AreaM2Cadastral = area;
            changed.Add(Fields.AreaM2Cadastral);
        }

        if (TermType != termType)
        {
            TermType = termType;
            changed.Add(Fields.TermType);
        }

        if (TermEndDate != termEndDate)
        {
            TermEndDate = termEndDate;
            changed.Add(Fields.TermEndDate);
        }

        // Chỉ hai trạng thái không báo lệch mới chuyển sang matched; lệch thì giữ tới khi cán bộ xử lý.
        if (SyncStatus is ParcelSyncStatus.Syncing or ParcelSyncStatus.NotFound)
        {
            SyncStatus = ParcelSyncStatus.Matched;
            changed.Add(Fields.SyncStatus);
        }

        if (SourceUpdatedAt != sourceUpdatedAt)
        {
            SourceUpdatedAt = sourceUpdatedAt;
            changed.Add(Fields.SourceUpdatedAt);
        }

        SyncedAt = fetchedAt;
        changed.Add(Fields.SyncedAt);
        Version++;
        return changed;
    }

    /// <summary>
    /// Văn bản ngăn chặn đang hiệu lực thì trade_status thành restricted (docs/01 mục 5; thứ tự ưu tiên
    /// not_digitized &gt; restricted). Không tự hạ restricted về tradable: gỡ chặn do cán bộ xác nhận
    /// (docs/05 mục 5.11 nguyên tắc 5).
    /// </summary>
    /// <returns>true khi trade_status đổi.</returns>
    public bool ApplyRestrictedStatus(ParcelRestriction? inForce)
    {
        if (inForce is null || TradeStatus is ParcelTradeStatus.NotDigitized or ParcelTradeStatus.Restricted)
        {
            return false;
        }

        TradeStatus = ParcelTradeStatus.Restricted;
        TradeStatusReason = ParcelRestriction.ReasonText(inForce.RestrictionType);
        return true;
    }

    private static void Set(string? current, string? value, Action<string> assign, string field, List<string> changed)
    {
        if (!string.Equals(current, value, StringComparison.Ordinal))
        {
            assign(value!);
            changed.Add(field);
        }
    }
}

/// <summary>Giấy chứng nhận: phần đồng bộ iLIS.</summary>
public sealed partial class Certificate
{
    /// <summary>certificate.ilis_certificate_id.</summary>
    public string? IlisCertificateId { get; private set; }

    /// <summary>Giấy chứng nhận mới thấy trên iLIS.</summary>
    public static Certificate FromIlis(
        Guid parcelId, string certificateNo, DateOnly? issuedDate, string? issuedBy, CertificateStatus status, string? ilisCertificateId, DateTimeOffset syncedAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParcelId = parcelId,
            CertificateNo = certificateNo,
            IssuedDate = issuedDate,
            IssuedBy = issuedBy,
            Status = status,
            IlisCertificateId = ilisCertificateId,
            SyncedAt = syncedAt,
            Version = 1,
        };

    /// <summary>Sao giá trị iLIS vào bản ghi; trả true khi có thay đổi ngoài synced_at.</summary>
    public bool ApplyIlis(DateOnly? issuedDate, CertificateStatus status, string? ilisCertificateId, DateTimeOffset syncedAt)
    {
        var changed = IssuedDate != issuedDate || Status != status
            || (ilisCertificateId is not null && !string.Equals(IlisCertificateId, ilisCertificateId, StringComparison.Ordinal));
        IssuedDate = issuedDate;
        Status = status;
        IlisCertificateId = ilisCertificateId ?? IlisCertificateId;
        SyncedAt = syncedAt;
        if (changed)
        {
            Version++;
        }

        return changed;
    }

    /// <summary>
    /// Ghi replaced_by_id theo iLIS (docs/05 mục 5.2 "Giấy chứng nhận bị thay", T4.C1): chỉ khi giấy này đang
    /// <c>replaced</c> và giấy thay nó thuộc cùng thửa. Trả true khi có thay đổi.
    /// </summary>
    public bool LinkReplacement(Certificate replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        if (Status != CertificateStatus.Replaced || replacement.Id == Id || replacement.ParcelId != ParcelId || ReplacedById == replacement.Id)
        {
            return false;
        }

        ReplacedById = replacement.Id;
        Version++;
        return true;
    }
}

/// <summary>Chủ sử dụng: phần đồng bộ iLIS.</summary>
public sealed partial class ParcelOwner
{
    /// <summary>parcel_owner.synced_at.</summary>
    public DateTimeOffset? SyncedAt { get; private set; }

    /// <summary>parcel_owner.version.</summary>
    public int Version { get; private set; } = 1;

    /// <summary>Đang là chủ sử dụng (valid_to rỗng).</summary>
    public bool IsCurrent => ValidTo is null;

    /// <summary>Chủ sử dụng mới thấy trên iLIS. citizen_id, organization_id do luồng liên kết danh tính ghi sau.</summary>
    public static ParcelOwner FromIlis(
        Guid parcelId,
        PartyKind ownerKind,
        string fullName,
        byte[]? nationalIdHash,
        string? nationalIdMasked,
        decimal? shareRatio,
        bool isPrimary,
        DateOnly validFrom,
        DateTimeOffset syncedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        return new ParcelOwner
        {
            Id = Guid.CreateVersion7(),
            ParcelId = parcelId,
            OwnerKind = ownerKind,
            FullName = fullName,
            NationalIdHash = nationalIdHash,
            NationalIdMasked = nationalIdMasked,
            ShareRatio = shareRatio,
            IsPrimary = isPrimary,
            ValidFrom = validFrom,
            MatchStatus = "matched",
            SyncedAt = syncedAt,
        };
    }

    /// <summary>iLIS không còn ghi người này là chủ sử dụng: đóng hiệu lực, không xoá (giữ lịch sử).</summary>
    public void Close(DateOnly validTo, DateTimeOffset syncedAt)
    {
        ValidTo = validTo;
        SyncedAt = syncedAt;
        Version++;
    }

    /// <summary>Sao loại chủ thể, tỷ lệ sở hữu; trả true khi có thay đổi.</summary>
    public bool ApplyIlis(PartyKind ownerKind, decimal? shareRatio, string? nationalIdMasked, DateTimeOffset syncedAt)
    {
        var changed = OwnerKind != ownerKind || ShareRatio != shareRatio;
        OwnerKind = ownerKind;
        ShareRatio = shareRatio;
        NationalIdMasked = nationalIdMasked ?? NationalIdMasked;
        SyncedAt = syncedAt;
        if (changed)
        {
            Version++;
        }

        return changed;
    }
}

/// <summary>Văn bản ngăn chặn: phần đồng bộ iLIS.</summary>
public sealed partial class ParcelRestriction
{
    /// <summary>parcel_restriction.synced_at.</summary>
    public DateTimeOffset? SyncedAt { get; private set; }

    /// <summary>
    /// Văn bản mới thấy trên iLIS (source = ilis_sync). Đã hết hiệu lực khi nhận thì ghi expired (chưa
    /// từng chặn), còn lại active, impact mặc định của db (block_all).
    /// CẦN CHỐT: CC-143 (mã cũ T1.6b-RESTRICTION-CONDITION) — điều kiện Điều 55 bị tác động theo loại văn bản. Mặc định:
    /// seizure tác động no_seizure (docs/03 mục 5.5 "thường {no_seizure}"), loại khác để rỗng; thế chấp
    /// và quy hoạch thu hồi đi vào kiểm bổ sung thứ năm "không bị hạn chế quyền", không phải một khoản.
    /// </summary>
    public static ParcelRestriction FromIlis(
        Guid parcelId,
        string documentNo,
        RestrictionType type,
        string issuingAuthority,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        DateOnly today,
        DateTimeOffset syncedAt)
    {
        if (effectiveTo is { } to && to < effectiveFrom)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("effective_to", "before_effective_from")]);
        }

        return new ParcelRestriction
        {
            Id = Guid.CreateVersion7(),
            ParcelId = parcelId,
            DocumentNo = documentNo,
            RestrictionType = type,
            IssuingAuthority = issuingAuthority,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            Status = effectiveTo is { } end && end < today ? RestrictionStatus.Expired : RestrictionStatus.Active,
            Impact = RestrictionImpact.BlockAll,
            AffectsCondition = type == RestrictionType.Seizure ? [VerificationConditionCode.NoSeizure] : [],
            Source = RestrictionSource.IlisSync,
            LastCheckedAt = syncedAt,
            SyncedAt = syncedAt,
            Version = 1,
        };
    }

    /// <summary>
    /// Sao giá trị iLIS vào văn bản do đồng bộ iLIS tạo. Văn bản nhập tay (toà án, ngân hàng, cán bộ)
    /// không bị ghi đè. Không đổi status: hết hiệu lực không tự gỡ chặn.
    /// </summary>
    /// <returns>true khi có thay đổi.</returns>
    public bool ApplyIlis(RestrictionType type, string issuingAuthority, DateOnly effectiveFrom, DateOnly? effectiveTo, DateTimeOffset syncedAt)
    {
        if (Source != RestrictionSource.IlisSync)
        {
            return false;
        }

        if (effectiveTo is { } to && to < effectiveFrom)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("effective_to", "before_effective_from")]);
        }

        var changed = RestrictionType != type || !string.Equals(IssuingAuthority, issuingAuthority, StringComparison.Ordinal)
            || EffectiveFrom != effectiveFrom || EffectiveTo != effectiveTo;
        RestrictionType = type;
        IssuingAuthority = issuingAuthority;
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
        LastCheckedAt = syncedAt;
        SyncedAt = syncedAt;
        if (changed)
        {
            Version++;
        }

        return changed;
    }

    /// <summary>
    /// iLIS không còn ghi nhận văn bản do đồng bộ tạo: chuyển pending_review chờ cán bộ xác nhận, không
    /// tự gỡ (docs/05 mục 5.11 nguyên tắc 5). Văn bản nhập tay không đổi.
    /// </summary>
    /// <returns>true khi có thay đổi.</returns>
    public bool MarkMissingFromIlis(DateTimeOffset syncedAt)
    {
        if (Source != RestrictionSource.IlisSync || !IsInForce)
        {
            return false;
        }

        Status = RestrictionStatus.PendingReview;
        LastCheckedAt = syncedAt;
        SyncedAt = syncedAt;
        Version++;
        return true;
    }

    /// <summary>Lý do hiển thị trade_status_reason khi thửa bị chặn.</summary>
    public static string ReasonText(RestrictionType type) => type switch
    {
        RestrictionType.Seizure => "Chưa thể giao dịch: thửa đất đang bị kê biên theo văn bản của cơ quan có thẩm quyền.",
        RestrictionType.Mortgage => "Chưa thể giao dịch: thửa đất đang thế chấp.",
        RestrictionType.PlanningRecovery => "Chưa thể giao dịch: thửa đất thuộc quy hoạch thu hồi đang hiệu lực.",
        RestrictionType.CourtOrder => "Chưa thể giao dịch: thửa đất có quyết định của Toà án đang hiệu lực.",
        _ => "Chưa thể giao dịch: thửa đất có văn bản ngăn chặn hoặc hạn chế quyền đang hiệu lực.",
    };
}
