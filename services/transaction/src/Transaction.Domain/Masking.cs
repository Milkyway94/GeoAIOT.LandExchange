using System.Text;

namespace Transaction.Domain;

/// <summary>
/// Dạng che một phần để hiển thị (docs/09 mục "Quy tắc che dữ liệu khi hiển thị", ADR-011). Cùng mẫu với
/// identity-service (Identity.Domain.Masking): ký tự che là "•", số định danh hiện 4 chữ số đầu và 3 chữ số
/// cuối, ví dụ 0920•••••417 (G-14). libs/dotnet chưa có hàm che dùng chung nên mỗi service giữ một bản.
/// </summary>
public static class Masking
{
    /// <summary>Ký tự che.</summary>
    public const char Dot = '•';

    // CẦN CHỐT: docs/09 mục "Quy tắc che dữ liệu khi hiển thị" — mẫu 4 đầu, 3 cuối còn chờ Sở Nông nghiệp
    // và Môi trường xác nhận; giữ cùng giá trị với identity-service cho tới khi có trả lời.
    private const int NationalIdHead = 4;
    private const int NationalIdTail = 3;

    /// <summary>Số định danh: hiện 4 chữ số đầu và 3 chữ số cuối, ví dụ 0920•••••417.</summary>
    public static string NationalId(string value) => KeepEnds(value, NationalIdHead, NationalIdTail);

    private static string KeepEnds(string value, int head, int tail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var trimmed = value.Trim();
        if (trimmed.Length <= head + tail)
        {
            return new string(Dot, trimmed.Length);
        }

        return new StringBuilder()
            .Append(trimmed, 0, head)
            .Append(Dot, trimmed.Length - head - tail)
            .Append(trimmed, trimmed.Length - tail, tail)
            .ToString();
    }
}
