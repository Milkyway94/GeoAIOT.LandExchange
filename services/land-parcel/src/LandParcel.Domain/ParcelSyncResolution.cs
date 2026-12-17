using Gddd.Errors;

namespace LandParcel.Domain;

/// <summary>
/// Hệ quả trên bản sao thửa đất của quyết định xử lý một lỗi đồng bộ (sync.error_resolved, docs/04 QT-I2,
/// QT-I3, QT-I4, QT-I6) và trạng thái "đang có hồ sơ" do transaction-service báo (SetParcelCaseHold, QT-R8).
/// Không ghi về iLIS (ràng buộc 3): chỉ sao giá trị iLIS vào bản sao khi cán bộ đã xác nhận theo iLIS.
/// </summary>
public sealed partial class Parcel
{
    /// <summary>
    /// Lý do hiển thị khi thửa đang có hồ sơ chưa kết thúc mà không biết mã hồ sơ (docs/04 QT-R8, task T4.C0, đề
    /// xuất của tài liệu).
    /// </summary>
    public const string CaseHoldReason = "Thửa đang có hồ sơ chưa kết thúc.";

    /// <summary>Lý do hiển thị kèm mã hồ sơ (QT-R8): "Thửa đang có hồ sơ &lt;case_code&gt; chưa kết thúc.".</summary>
    public static string CaseHoldReasonFor(string? caseCode) =>
        string.IsNullOrWhiteSpace(caseCode) ? CaseHoldReason : $"Thửa đang có hồ sơ {caseCode.Trim()} chưa kết thúc.";

    /// <summary>
    /// QT-I2 với lỗi e_area_diff: cán bộ xác nhận theo hệ thống ngoài, bản sao lấy diện tích theo trích lục
    /// iLIS vào area_m2_cadastral (cùng cột ảnh dữ liệu iLIS ghi, task T2.C1).
    /// CẦN CHỐT: T2.7b-AREA-BASIS — xác nhận theo iLIS có đổi cả area_m2 (diện tích làm cơ sở giao dịch) không.
    /// Mặc định không: area_m2 giữ nguyên tới khi chủ đầu tư chốt.
    /// </summary>
    /// <returns>true khi có thay đổi.</returns>
    public bool ApplyResolvedCadastralArea(decimal areaM2Cadastral)
    {
        if (areaM2Cadastral <= 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("area_m2", "must_be_positive")]);
        }

        var area = decimal.Round(areaM2Cadastral, 2);
        if (AreaM2Cadastral == area)
        {
            return false;
        }

        AreaM2Cadastral = area;
        Version++;
        return true;
    }

    /// <summary>
    /// QT-I4: mở lại giao dịch sau khi cán bộ đóng lỗi đồng bộ với <c>unlock_parcel = true</c>. Bên gọi bảo đảm
    /// không còn lỗi đồng bộ mở trên thửa. sync_status đang báo lệch trở về matched; trade_status locked trở về
    /// tradable, hoặc restricted nếu còn văn bản chặn toàn bộ chưa gỡ (thứ tự ưu tiên docs/01 mục 5). Trạng thái
    /// khác (not_digitized, restricted, in_case, tradable) giữ nguyên.
    /// </summary>
    public SyncUnlockOutcome UnlockAfterSyncResolution(IEnumerable<ParcelRestriction> restrictions)
    {
        ArgumentNullException.ThrowIfNull(restrictions);
        var previousTrade = TradeStatus;
        var previousSync = SyncStatus;
        if (ParcelLockPolicy.TryGetErrorCode(SyncStatus, out _))
        {
            SyncStatus = ParcelSyncStatus.Matched;
        }

        if (TradeStatus == ParcelTradeStatus.Locked)
        {
            var holding = restrictions.Where(r => r.HoldsRestriction).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
            if (holding is not null)
            {
                TradeStatus = ParcelTradeStatus.Restricted;
                TradeStatusReason = ParcelRestriction.ReasonText(holding.RestrictionType);
            }
            else
            {
                TradeStatus = ParcelTradeStatus.Tradable;
                TradeStatusReason = null;
            }
        }

        var changed = previousTrade != TradeStatus || previousSync != SyncStatus;
        if (changed)
        {
            Version++;
        }

        return new SyncUnlockOutcome(changed, previousTrade, TradeStatus, previousSync, SyncStatus);
    }

    /// <summary>
    /// QT-I3: cán bộ chọn phường, xã hiện hành cho thửa có địa chỉ cũ chưa giải được, qua hàng đợi lỗi đồng bộ.
    /// Như <see cref="ConfirmAdminUnit"/>, nhưng chọn lại đúng đơn vị đã xác nhận thì không lỗi (giao lại sự kiện).
    /// </summary>
    /// <returns>true khi có thay đổi.</returns>
    public bool SelectAdminUnitFromSyncResolution(string adminUnitCode, IReadOnlyCollection<string> candidateCodes, Guid? officerId, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(candidateCodes);
        if (AddressResolutionStatus == Domain.AddressResolutionStatus.Confirmed
            && string.Equals(AdminUnitCode, adminUnitCode, StringComparison.Ordinal))
        {
            return false;
        }

        if (!candidateCodes.Contains(adminUnitCode, StringComparer.Ordinal))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, "Đơn vị hành chính không thuộc danh sách ứng viên.",
                details: [new ErrorDetail("admin_unit_code", "not_a_candidate")]);
        }

        AdminUnitCode = adminUnitCode;
        AddressResolutionStatus = Domain.AddressResolutionStatus.Confirmed;
        AddressConfirmedBy = officerId;
        AddressConfirmedAt = at;
        Version++;
        return true;
    }

    /// <summary>
    /// transaction-service báo thửa có hay không còn hồ sơ mở (SetParcelCaseHold, QT-R8). Thứ tự ưu tiên
    /// not_digitized &gt; restricted &gt; locked &gt; in_case &gt; tradable: chỉ chuyển giữa tradable và in_case,
    /// trạng thái cao hơn giữ nguyên. Gọi lại cùng giá trị không đổi gì (idempotent). Khi đặt in_case,
    /// trade_status_reason ghi mã hồ sơ (SetParcelCaseHoldRequest.case_code, task T4.C0); không có mã thì câu không
    /// kèm mã. Không bao giờ ghi case_id: chuỗi này hiển thị cho công dân (QT-R8).
    /// </summary>
    public TradeStatusChange SetCaseHold(bool hasOpenCase, string? caseCode = null)
    {
        var previous = TradeStatus;
        if (hasOpenCase && TradeStatus == ParcelTradeStatus.Tradable)
        {
            TradeStatus = ParcelTradeStatus.InCase;
            TradeStatusReason = CaseHoldReasonFor(caseCode);
        }
        else if (!hasOpenCase && TradeStatus == ParcelTradeStatus.InCase)
        {
            TradeStatus = ParcelTradeStatus.Tradable;
            TradeStatusReason = null;
        }
        else
        {
            return TradeStatusChange.None(previous);
        }

        Version++;
        return new TradeStatusChange(true, previous, TradeStatus);
    }
}

/// <summary>Kết quả của <see cref="Parcel.UnlockAfterSyncResolution"/>.</summary>
/// <param name="Changed">Có thay đổi.</param>
/// <param name="PreviousTradeStatus">trade_status trước.</param>
/// <param name="TradeStatus">trade_status sau.</param>
/// <param name="PreviousSyncStatus">sync_status trước.</param>
/// <param name="SyncStatus">sync_status sau.</param>
public sealed record SyncUnlockOutcome(
    bool Changed, ParcelTradeStatus PreviousTradeStatus, ParcelTradeStatus TradeStatus, ParcelSyncStatus PreviousSyncStatus, ParcelSyncStatus SyncStatus)
{
    /// <summary>
    /// Khoá do lệch dữ liệu vừa được gỡ: sync_status hết báo lệch, hoặc trade_status rời locked. Đúng điều kiện phát
    /// parcel.unlocked (contracts/events/schemas/parcel.unlocked.v1, task T2.C3): kể cả khi thửa vẫn restricted vì
    /// văn bản ngăn chặn; sự kiện không nói thửa đã giao dịch được.
    /// </summary>
    public bool MismatchLockReleased =>
        (ParcelLockPolicy.TryGetErrorCode(PreviousSyncStatus, out _) && !ParcelLockPolicy.TryGetErrorCode(SyncStatus, out _))
        || (PreviousTradeStatus == ParcelTradeStatus.Locked && TradeStatus != ParcelTradeStatus.Locked);
}
