namespace Transaction.Domain;

/// <summary>Căn cứ của giá trị giao dịch đem so ngưỡng duyệt hai cấp (CaseApproveResult.transaction_value_basis).</summary>
public enum TransactionValueBasis
{
    /// <summary>Giá khai.</summary>
    DeclaredPrice,

    /// <summary>Giá tham chiếu (bảng giá đất nhân hệ số K nhân diện tích).</summary>
    ReferencePrice,

    /// <summary>Số tiền nghĩa vụ được bảo đảm (thế chấp).</summary>
    SecuredAmount,

    /// <summary>Tổng tiền thuê cả thời hạn (cho thuê).</summary>
    TotalRent,

    /// <summary>Không xác định được.</summary>
    None,
}

/// <summary>Điều khoản thuê dùng tính tổng tiền thuê.</summary>
/// <param name="LeaseFrom">Ngày bắt đầu thuê.</param>
/// <param name="LeaseTo">Ngày kết thúc thuê.</param>
/// <param name="RentAmountVnd">Tiền thuê mỗi kỳ (lump_sum: tổng).</param>
/// <param name="RentCycle">Chu kỳ trả.</param>
public sealed record LeaseTerms(DateOnly LeaseFrom, DateOnly LeaseTo, long RentAmountVnd, LeaseRentCycle RentCycle);

/// <summary>Giá trị giao dịch và căn cứ.</summary>
/// <param name="AmountVnd">Giá trị, đồng; null khi không xác định được.</param>
/// <param name="Basis">Căn cứ.</param>
public sealed record TransactionValue(long? AmountVnd, TransactionValueBasis Basis)
{
    /// <summary>Không xác định được: không coi là vượt ngưỡng (BR-060).</summary>
    public static TransactionValue Unknown { get; } = new(null, TransactionValueBasis.None);

    /// <summary>Vượt ngưỡng duyệt hai cấp (lớn hơn ngưỡng).</summary>
    public bool Exceeds(long thresholdVnd) => AmountVnd is { } v && v > thresholdVnd;
}

/// <summary>
/// Giá trị giao dịch theo hình thức (BR-060, docs/04 QT-AC14; đề xuất của tài liệu, CẦN CHỐT: CC-208). Hàm thuần:
/// transfer giá khai; gift, inheritance giá khai, không có thì giá tham chiếu; mortgage số tiền được bảo đảm; lease tổng
/// tiền thuê (lump_sum là rent_amount_vnd, chu kỳ khác nhân số kỳ trong [lease_from, lease_to), kỳ lẻ tính tròn một kỳ).
/// </summary>
public static class TransactionValues
{
    /// <summary>Tính giá trị giao dịch.</summary>
    public static TransactionValue Of(CaseType caseType, long? declaredPriceVnd, long? referencePriceVnd, long? securedAmountVnd, LeaseTerms? lease)
    {
        var declared = declaredPriceVnd is > 0 ? declaredPriceVnd : null;
        var reference = referencePriceVnd is > 0 ? referencePriceVnd : null;
        return caseType switch
        {
            CaseType.Transfer => declared is { } d ? new(d, TransactionValueBasis.DeclaredPrice) : TransactionValue.Unknown,
            CaseType.Gift or CaseType.Inheritance => declared is { } d2 ? new(d2, TransactionValueBasis.DeclaredPrice)
                : reference is { } r ? new(r, TransactionValueBasis.ReferencePrice) : TransactionValue.Unknown,
            CaseType.Mortgage => securedAmountVnd is > 0 ? new(securedAmountVnd, TransactionValueBasis.SecuredAmount) : TransactionValue.Unknown,
            CaseType.Lease => lease is null ? TransactionValue.Unknown : new(TotalRent(lease), TransactionValueBasis.TotalRent),
            _ => TransactionValue.Unknown,
        };
    }

    /// <summary>Tổng tiền thuê cả thời hạn.</summary>
    public static long TotalRent(LeaseTerms lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (lease.RentCycle == LeaseRentCycle.LumpSum)
        {
            return lease.RentAmountVnd;
        }

        return checked(lease.RentAmountVnd * Periods(lease.LeaseFrom, lease.LeaseTo, lease.RentCycle));
    }

    /// <summary>Số kỳ trả trong [from, to), kỳ lẻ tính tròn một kỳ.</summary>
    public static int Periods(DateOnly from, DateOnly to, LeaseRentCycle cycle)
    {
        var months = cycle switch
        {
            LeaseRentCycle.Monthly => 1,
            LeaseRentCycle.Quarterly => 3,
            LeaseRentCycle.Semiannual => 6,
            LeaseRentCycle.Yearly => 12,
            _ => throw new ArgumentOutOfRangeException(nameof(cycle)),
        };
        var count = 0;
        while (from.AddMonths(count * months) < to)
        {
            count++;
        }

        return count;
    }
}
