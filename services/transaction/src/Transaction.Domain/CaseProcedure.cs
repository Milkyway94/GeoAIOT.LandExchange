namespace Transaction.Domain;

/// <summary>Một bước hiển thị trong thủ tục của một hình thức giao dịch.</summary>
/// <param name="StepNo">Bước hiển thị 1–8 (transaction_case.step_no).</param>
/// <param name="StepLabel">Nhãn bước cho công dân.</param>
/// <param name="Applies">false với bước hình thức này bỏ qua.</param>
/// <param name="HandledBy">Bên thực hiện (docs/01 mục 1, dòng "Ai làm"), chuỗi hiển thị.</param>
public sealed record ProcedureStep(int StepNo, string StepLabel, bool Applies, string? HandledBy);

/// <summary>
/// Bước áp dụng theo hình thức (docs/01 mục 1, bảng so sánh năm hình thức; mục 3.5): bốn hình thức khác chuyển nhượng
/// bỏ bước 4 (công bố tin) và bước 5 (đặt cọc). Thời hạn từng bước do tầng ứng dụng đọc từ system_setting.
/// </summary>
public static class CaseProcedure
{
    /// <summary>Tám bước hiển thị của <paramref name="caseType"/>.</summary>
    public static IReadOnlyList<ProcedureStep> Steps(CaseType caseType)
    {
        var listing = caseType == CaseType.Transfer;
        return
        [
            new(1, CaseStateMachine.StepLabel(1), true, "Công dân, người đại diện tổ chức hoặc người được uỷ quyền"),
            new(2, CaseStateMachine.StepLabel(2), true, "Cán bộ tiếp nhận của Uỷ ban nhân dân cấp xã"),
            new(3, CaseStateMachine.StepLabel(3), true, "Cán bộ xác thực của chi nhánh Văn phòng Đăng ký đất đai"),
            new(4, CaseStateMachine.StepLabel(4), listing, listing ? "Hệ thống công bố sau khi hồ sơ được duyệt" : null),
            new(5, CaseStateMachine.StepLabel(5), listing, listing ? "Bên nhận chuyển nhượng nộp cọc; Kho bạc Nhà nước giữ tiền" : null),

            // CẦN CHỐT: bước 6 của lease (hợp đồng thuê có bắt buộc công chứng không, docs/01 mục 1); máy trạng thái hiện
            // đi qua contract_signing cho mọi hình thức nên để applies = true.
            new(6, CaseStateMachine.StepLabel(6), true, "Tổ chức công chứng; các bên giao dịch"),
            new(7, CaseStateMachine.StepLabel(7), true, "Cán bộ chi nhánh Văn phòng Đăng ký đất đai; cơ quan thuế xác định nghĩa vụ tài chính"),
            new(8, CaseStateMachine.StepLabel(8), true, null),
        ];
    }
}
