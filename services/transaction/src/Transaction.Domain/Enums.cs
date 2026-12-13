namespace Transaction.Domain;

// Enum Postgres lấy đúng từ db/common, db/shared, db/transaction (migrations). Tên thành viên PascalCase đổi
// sang snake_case bằng EnumText và bằng bộ dịch tên của Npgsql; không tự đặt giá trị mới.

/// <summary>common.case_type.</summary>
public enum CaseType
{
    /// <summary>Chuyển nhượng.</summary>
    Transfer,

    /// <summary>Tặng cho.</summary>
    Gift,

    /// <summary>Thế chấp.</summary>
    Mortgage,

    /// <summary>Thừa kế.</summary>
    Inheritance,

    /// <summary>Cho thuê.</summary>
    Lease,
}

/// <summary>common.case_state (chương 01 mục 3.2). Không thêm trạng thái.</summary>
public enum CaseState
{
    /// <summary>Nháp.</summary>
    Draft,

    /// <summary>Đã gửi.</summary>
    Submitted,

    /// <summary>Đã tiếp nhận.</summary>
    Received,

    /// <summary>Đang xác thực.</summary>
    Verifying,

    /// <summary>Chờ lãnh đạo duyệt.</summary>
    PendingLeaderApproval,

    /// <summary>Đã công bố.</summary>
    Published,

    /// <summary>Đã giữ cọc.</summary>
    DepositHeld,

    /// <summary>Đang ký hợp đồng.</summary>
    ContractSigning,

    /// <summary>Đang đăng bộ.</summary>
    Registering,

    /// <summary>Hoàn tất.</summary>
    Completed,

    /// <summary>Chờ bổ sung.</summary>
    AwaitingSupplement,

    /// <summary>Tạm dừng.</summary>
    Suspended,

    /// <summary>Từ chối về nội dung (khiếu nại 30 ngày).</summary>
    Rejected,

    /// <summary>Trả lại vì quá hạn bổ sung (nộp hồ sơ mới).</summary>
    Returned,

    /// <summary>Đã huỷ hoặc rút.</summary>
    Cancelled,
}

/// <summary>common.case_party_role.</summary>
public enum CasePartyRole
{
    /// <summary>Bên chuyển nhượng.</summary>
    Transferor,

    /// <summary>Bên nhận chuyển nhượng.</summary>
    Transferee,

    /// <summary>Đồng sở hữu.</summary>
    CoOwner,

    /// <summary>Người được uỷ quyền.</summary>
    Delegate,

    /// <summary>Tổ chức công chứng.</summary>
    NotaryOffice,

    /// <summary>Bên tặng cho.</summary>
    Donor,

    /// <summary>Bên nhận tặng cho.</summary>
    Donee,

    /// <summary>Người để lại di sản.</summary>
    Decedent,

    /// <summary>Người nhận thừa kế.</summary>
    Heir,

    /// <summary>Bên thế chấp.</summary>
    Mortgagor,

    /// <summary>Bên nhận thế chấp.</summary>
    Mortgagee,

    /// <summary>Bên cho thuê.</summary>
    Lessor,

    /// <summary>Bên thuê.</summary>
    Lessee,
}

/// <summary>common.party_kind.</summary>
public enum PartyKind
{
    /// <summary>Công dân.</summary>
    Citizen,

    /// <summary>Tổ chức.</summary>
    Organization,
}

/// <summary>common.verification_condition_code: đúng 4 khoản Điều 55 Luật Kinh doanh bất động sản 2023.</summary>
public enum VerificationConditionCode
{
    /// <summary>Khoản 1: có Giấy chứng nhận.</summary>
    HasCertificate,

    /// <summary>Khoản 2: không tranh chấp đang thụ lý.</summary>
    NoDispute,

    /// <summary>Khoản 3: không bị kê biên.</summary>
    NoSeizure,

    /// <summary>Khoản 4: còn thời hạn sử dụng đất.</summary>
    WithinTerm,
}

/// <summary>transaction.verification_result.</summary>
public enum VerificationResult
{
    /// <summary>Đạt.</summary>
    Pass,

    /// <summary>Không đạt.</summary>
    Fail,

    /// <summary>Chưa kiểm.</summary>
    Pending,

    /// <summary>Phải tra cứu thủ công.</summary>
    ManualCheck,
}

/// <summary>transaction.verification_data_source.</summary>
public enum VerificationDataSource
{
    /// <summary>VNPT iLIS.</summary>
    Ilis,

    /// <summary>Cơ sở dữ liệu quốc gia về dân cư.</summary>
    NationalPopulationDb,

    /// <summary>Uỷ ban nhân dân cấp xã.</summary>
    WardCommittee,

    /// <summary>Cơ quan Thi hành án dân sự.</summary>
    EnforcementAgency,

    /// <summary>Toà án nhân dân.</summary>
    Court,

    /// <summary>Cơ sở dữ liệu quy hoạch.</summary>
    PlanningDb,

    /// <summary>Cán bộ tra cứu thủ công.</summary>
    OfficerManual,
}

/// <summary>
/// transaction.supplementary_check_code (V005, task T2.C3): kiểm bổ sung thứ năm, KHÔNG thuộc Điều 55 (không thêm giá trị
/// thứ năm vào verification_condition_code).
/// </summary>
public enum SupplementaryCheckCode
{
    /// <summary>Không bị hạn chế quyền (Luật Đất đai 2024).</summary>
    NoRightRestriction,
}

/// <summary>transaction.supplement_status.</summary>
public enum SupplementStatus
{
    /// <summary>Đang mở.</summary>
    Open,

    /// <summary>Đã nộp bổ sung.</summary>
    Fulfilled,

    /// <summary>Quá hạn.</summary>
    Expired,

    /// <summary>Huỷ.</summary>
    Cancelled,
}

/// <summary>transaction.risk_flag_code.</summary>
public enum RiskFlagCode
{
    /// <summary>Khai giá thấp.</summary>
    LowPrice,

    /// <summary>Sang tay nhanh.</summary>
    QuickResale,

    /// <summary>Gom nhiều thửa.</summary>
    LandAccumulation,

    /// <summary>Giá trị lớn.</summary>
    HighValue,

    /// <summary>Lệch chủ sử dụng.</summary>
    OwnerMismatch,

    /// <summary>Lệch diện tích.</summary>
    AreaMismatch,
}

/// <summary>transaction.risk_flag_status.</summary>
public enum RiskFlagStatus
{
    /// <summary>Mở.</summary>
    Open,

    /// <summary>Đã rà soát.</summary>
    Reviewed,

    /// <summary>Bỏ qua (bắt buộc ghi chú).</summary>
    Dismissed,
}

/// <summary>transaction.listing_status.</summary>
public enum ListingStatus
{
    /// <summary>Chờ xác thực.</summary>
    PendingVerification,

    /// <summary>Đã công bố.</summary>
    Published,

    /// <summary>Đã đặt cọc.</summary>
    Deposited,

    /// <summary>Hoàn tất.</summary>
    Completed,

    /// <summary>Đã gỡ.</summary>
    Delisted,

    /// <summary>Hết hạn.</summary>
    Expired,

    /// <summary>Bị hạn chế (thửa có ngăn chặn).</summary>
    Restricted,
}

/// <summary>common.land_use_term_type.</summary>
public enum LandUseTermType
{
    /// <summary>Lâu dài.</summary>
    Indefinite,

    /// <summary>Có thời hạn.</summary>
    FixedTerm,
}

/// <summary>shared.parcel_trade_status.</summary>
public enum ParcelTradeStatus
{
    /// <summary>Giao dịch được.</summary>
    Tradable,

    /// <summary>Bị hạn chế.</summary>
    Restricted,

    /// <summary>Đang có hồ sơ.</summary>
    InCase,

    /// <summary>Tạm khoá vì lệch dữ liệu iLIS.</summary>
    Locked,

    /// <summary>Chưa số hoá.</summary>
    NotDigitized,
}

/// <summary>shared.parcel_sync_status.</summary>
public enum ParcelSyncStatus
{
    /// <summary>Khớp.</summary>
    Matched,

    /// <summary>Đang đồng bộ.</summary>
    Syncing,

    /// <summary>Lệch chủ sử dụng.</summary>
    MismatchedOwner,

    /// <summary>Lệch diện tích.</summary>
    MismatchedArea,

    /// <summary>Lệch địa chỉ.</summary>
    MismatchedAddress,

    /// <summary>Không tìm thấy.</summary>
    NotFound,
}

/// <summary>Đổi enum sang chuỗi snake_case của Postgres và ngược lại.</summary>
public static class EnumText
{
    /// <summary>Tên thành viên PascalCase thành snake_case (PendingLeaderApproval → pending_leader_approval).</summary>
    public static string ToSnake(string memberName)
    {
        ArgumentException.ThrowIfNullOrEmpty(memberName);
        var builder = new System.Text.StringBuilder(memberName.Length + 4);
        for (var i = 0; i < memberName.Length; i++)
        {
            var c = memberName[i];
            if (i > 0 && char.IsUpper(c))
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    /// <summary>Giá trị chuỗi của một enum.</summary>
    public static string Of<TEnum>(TEnum value)
        where TEnum : struct, Enum => ToSnake(value.ToString());

    /// <summary>Đọc chuỗi snake_case; không khớp thì trả false.</summary>
    public static bool TryParse<TEnum>(string? text, out TEnum value)
        where TEnum : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(Of(candidate), text, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}
