using Gddd.DataMasking;
using System.Text;
using System.Text.RegularExpressions;

namespace Transaction.Domain;

/// <summary>Đơn nộp đang chờ tiền về, đầu vào của đối soát.</summary>
/// <param name="OrderId">payment_order.id.</param>
/// <param name="CaseId">Hồ sơ.</param>
/// <param name="CaseCode">Mã hồ sơ.</param>
/// <param name="OrderCode">Mã đơn nộp.</param>
/// <param name="AmountVnd">Tổng tiền phải nộp.</param>
public sealed record OpenOrder(Guid OrderId, Guid CaseId, string CaseCode, string OrderCode, decimal AmountVnd);

/// <summary>Kết quả đối chiếu một dòng sao kê có (tiền vào).</summary>
/// <param name="Status">matched, unmatched_reference, amount_mismatch hoặc missing_in_platform.</param>
/// <param name="Order">Đơn khớp (chỉ khi matched hoặc lệch số tiền với đúng một đơn).</param>
/// <param name="CaseId">Hồ sơ nhận ra từ nội dung chuyển khoản.</param>
/// <param name="PlatformAmountVnd">Số tiền theo sàn.</param>
public sealed record CreditMatch(ReconciliationStatus Status, OpenOrder? Order, Guid? CaseId, decimal? PlatformAmountVnd);

/// <summary>
/// Đối chiếu dòng sao kê Kho bạc với đơn nộp của sàn (docs/03 mục 8.6, docs/05 mục 5.5 và 5.10). Hàm thuần. Khớp khi
/// nội dung chuyển khoản chứa mã đơn hoặc mã hồ sơ và số tiền bằng đúng số phải nộp. Lệch thì trả trạng thái lệch để
/// cán bộ xử lý; không làm tròn, không tự chọn khi có nhiều ứng viên, không sửa số tiền.
/// </summary>
public static partial class TreasuryMatcher
{
    /// <summary>Đối chiếu một dòng tiền vào.</summary>
    public static CreditMatch MatchCredit(string? memo, decimal amountVnd, IReadOnlyList<OpenOrder> openOrders)
    {
        ArgumentNullException.ThrowIfNull(openOrders);
        var text = Normalize(memo);
        if (text.Length == 0)
        {
            return new(ReconciliationStatus.UnmatchedReference, null, null, null);
        }

        // 1. Mã đơn nộp ghi trong nội dung.
        var byOrder = openOrders.Where(o => ContainsToken(text, o.OrderCode)).ToList();
        if (byOrder.Count == 1)
        {
            var o = byOrder[0];
            return o.AmountVnd == amountVnd
                ? new(ReconciliationStatus.Matched, o, o.CaseId, o.AmountVnd)
                : new(ReconciliationStatus.AmountMismatch, o, o.CaseId, o.AmountVnd);
        }

        // 2. Mã hồ sơ ghi trong nội dung (QT-F3: "<case_code> <số định danh che một phần>").
        var codes = CaseCodes(text);
        if (codes.Count == 0)
        {
            return new(ReconciliationStatus.UnmatchedReference, null, null, null);
        }

        var candidates = openOrders.Where(o => codes.Contains(o.CaseCode)).ToList();
        if (candidates.Count == 0)
        {
            // Nội dung có mã hồ sơ nhưng sàn không có đơn nào đang chờ: Kho bạc có mà sàn không có.
            return new(ReconciliationStatus.MissingInPlatform, null, null, null);
        }

        var caseIds = candidates.Select(o => o.CaseId).Distinct().ToList();
        var caseId = caseIds.Count == 1 ? caseIds[0] : (Guid?)null;
        var exact = candidates.Where(o => o.AmountVnd == amountVnd).ToList();
        if (exact.Count == 1)
        {
            return new(ReconciliationStatus.Matched, exact[0], exact[0].CaseId, exact[0].AmountVnd);
        }

        if (exact.Count > 1)
        {
            // Nhiều đơn cùng số tiền: không tự chọn, chuyển cán bộ gán.
            return new(ReconciliationStatus.UnmatchedReference, null, caseId, amountVnd);
        }

        return candidates.Count == 1
            ? new(ReconciliationStatus.AmountMismatch, candidates[0], candidates[0].CaseId, candidates[0].AmountVnd)
            : new(ReconciliationStatus.AmountMismatch, null, caseId, null);
    }

    /// <summary>Mã hồ sơ dạng CT-NK-025-148 xuất hiện trong nội dung (đã chuẩn hoá).</summary>
    public static IReadOnlySet<string> CaseCodes(string normalizedMemo) =>
        CaseCodePattern().Matches(normalizedMemo).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>Chữ hoa, bỏ dấu tiếng Việt, gộp khoảng trắng.</summary>
    public static string Normalize(string? memo)
    {
        if (string.IsNullOrWhiteSpace(memo))
        {
            return string.Empty;
        }

        var decomposed = memo.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                builder.Append(ch switch { 'đ' => 'd', 'Đ' => 'D', _ => ch });
            }
        }

        return Whitespace().Replace(builder.ToString().ToUpperInvariant(), " ").Trim();
    }

    private static bool ContainsToken(string text, string code)
    {
        var index = text.IndexOf(code, StringComparison.Ordinal);
        while (index >= 0)
        {
            var end = index + code.Length;
            var leftOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]) && text[index - 1] != '-';
            var rightOk = end == text.Length || !char.IsLetterOrDigit(text[end]) && text[end] != '-';
            if (leftOk && rightOk)
            {
                return true;
            }

            index = text.IndexOf(code, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    [GeneratedRegex(@"(?<![A-Z0-9])[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex CaseCodePattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}

/// <summary>Mã đơn nộp và nội dung chuyển khoản do server sinh (QT-F3).</summary>
public static class PaymentCodes
{
    /// <summary>code_kind của business_code_sequence (chk_bcs_kind).</summary>
    public const string OrderCodeKind = "payment_order";

    /// <summary>
    /// Mã đơn nộp DN-&lt;năm&gt;-&lt;6 chữ số&gt; (docs/03 mục 2.2, docs/04 QT-F22): số thứ tự toàn thành phố theo năm giờ Việt
    /// Nam, dùng chung cho đơn nộp nghĩa vụ tài chính và đơn nộp tiền cọc. CẦN CHỐT: CC-200.
    /// </summary>
    public static string OrderCode(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, 999_999L);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"DN-{year}-{sequence:000000}");
    }

    /// <summary>
    /// Nội dung chuyển khoản theo QT-F3: "&lt;case_code&gt; &lt;số định danh che một phần&gt;", giống nhau cho mọi cách nộp
    /// (online_gateway, bank_transfer, counter). Phần số định danh theo mẫu che chung 0920•••••417
    /// (<see cref="Masking.NormalizeMaskedNationalId"/>, docs/09 mục 9.4, task T4.C0). Bên nộp chưa có số che (tổ chức) hoặc số
    /// che không đưa được về mẫu chung thì chỉ mã hồ sơ. Ký tự "•" qua ngân hàng, Kho bạc: CẦN CHỐT: CC-222.
    /// </summary>
    public static string TransferMemo(string caseCode, string? nationalIdMasked) =>
        Masking.NormalizeMaskedNationalId(nationalIdMasked) is { } masked ? caseCode + " " + masked : caseCode;
}
