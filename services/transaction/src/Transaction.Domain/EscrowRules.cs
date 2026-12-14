namespace Transaction.Domain;

/// <summary>Lý do không ghi nhận được một biến động tiền cọc.</summary>
public enum EscrowMovementDenial
{
    /// <summary>Được phép.</summary>
    None,

    /// <summary>Tiền cọc đang tranh chấp: giữ nguyên tại Kho bạc (QT-F11, BR-044). Sàn không phán quyết.</summary>
    Disputed,

    /// <summary>Khoản cọc đã giải ngân hoặc đã hoàn trả.</summary>
    Closed,

    /// <summary>deposit_in chỉ sinh từ đối soát Kho bạc khớp, không ghi tay.</summary>
    DepositInByReconciliationOnly,

    /// <summary>release_out khi hồ sơ chưa có hợp đồng công chứng (QT-F12, BR-041).</summary>
    NotNotarized,

    /// <summary>refund_out khi hồ sơ không ở suspended, rejected, returned, cancelled (QT-F12).</summary>
    CaseStateNotRefundable,

    /// <summary>Giải ngân, hoàn trả phải đúng toàn bộ số tiền cọc (BR-043: hoàn trả nguyên vẹn, không trừ phí).</summary>
    AmountNotFull,
}

/// <summary>
/// Quy tắc tiền đặt cọc (docs/01 mục 10, docs/04 QT-F9..F12). Sàn không ra lệnh chuyển tiền: mỗi biến động là việc Kho bạc
/// đã làm, cán bộ ghi nhận kèm mã giao dịch Kho bạc. Không có quy tắc nào tự sinh refund_out khi hồ sơ tạm dừng
/// (QD-COC-01) và không có đường nào cho sàn phán quyết tranh chấp (CLAUDE.md ràng buộc 5).
/// </summary>
public static class EscrowRules
{
    /// <summary>Trạng thái hồ sơ cho phép ghi nhận hoàn trả (QT-F12).</summary>
    public static IReadOnlySet<CaseState> RefundableCaseStates { get; } = new HashSet<CaseState>
    {
        CaseState.Suspended, CaseState.Rejected, CaseState.Returned, CaseState.Cancelled,
    };

    /// <summary>Khoản cọc còn tiền ở Kho bạc.</summary>
    public static bool IsHeld(EscrowStatus status) => status is EscrowStatus.Holding or EscrowStatus.Overdue or EscrowStatus.Disputed;

    /// <summary>Kiểm một biến động trước khi ghi.</summary>
    public static EscrowMovementDenial Check(
        EscrowStatus status, CaseState caseState, bool notarized, EscrowMovementType type, decimal depositAmount, decimal movementAmount)
    {
        if (status == EscrowStatus.Disputed)
        {
            return EscrowMovementDenial.Disputed;
        }

        if (status is EscrowStatus.Released or EscrowStatus.Refunded)
        {
            return EscrowMovementDenial.Closed;
        }

        return type switch
        {
            EscrowMovementType.DepositIn => EscrowMovementDenial.DepositInByReconciliationOnly,
            EscrowMovementType.ReleaseOut when !notarized => EscrowMovementDenial.NotNotarized,
            EscrowMovementType.RefundOut when !RefundableCaseStates.Contains(caseState) => EscrowMovementDenial.CaseStateNotRefundable,
            EscrowMovementType.ReleaseOut or EscrowMovementType.RefundOut when movementAmount != depositAmount => EscrowMovementDenial.AmountNotFull,
            _ => EscrowMovementDenial.None,
        };
    }

    /// <summary>Trạng thái sau khi ghi nhận biến động; adjustment không đổi trạng thái.</summary>
    public static EscrowStatus After(EscrowStatus status, EscrowMovementType type) => type switch
    {
        EscrowMovementType.ReleaseOut => EscrowStatus.Released,
        EscrowMovementType.RefundOut => EscrowStatus.Refunded,
        _ => status,
    };

    /// <summary>Quá hạn giữ (BR-042): chỉ chuyển overdue để cảnh báo, không tự giải ngân, không tự hoàn trả.</summary>
    public static bool IsOverdue(EscrowStatus status, DateTimeOffset? holdUntil, DateTimeOffset now) =>
        status == EscrowStatus.Holding && holdUntil is { } h && h < now;

    /// <summary>Che số tài khoản: "•••• " cộng bốn số cuối.</summary>
    public static string MaskAccount(string account)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        var digits = new string([.. account.Where(char.IsLetterOrDigit)]);
        return "•••• " + (digits.Length <= 4 ? digits : digits[^4..]);
    }
}
