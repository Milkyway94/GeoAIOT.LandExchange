namespace Transaction.Domain;

/// <summary>
/// Máy trạng thái hồ sơ theo bảng chuyển trạng thái chương 01 mục 3.2 (D-02 theo tài liệu). Không thêm trạng thái,
/// không có đường nào ra khỏi completed, rejected, returned, cancelled.
/// </summary>
public static class CaseStateMachine
{
    /// <summary>Trạng thái mở (chương 01 mục 3.2, BR-030, chương 03 mục 6.14): chuyển sang suspended được.</summary>
    public static IReadOnlySet<CaseState> OpenStates { get; } = new HashSet<CaseState>
    {
        CaseState.Submitted, CaseState.Received, CaseState.Verifying, CaseState.PendingLeaderApproval,
        CaseState.AwaitingSupplement, CaseState.Published, CaseState.DepositHeld, CaseState.ContractSigning,
        CaseState.Registering,
    };

    /// <summary>Trạng thái đóng: không có cạnh ra.</summary>
    public static IReadOnlySet<CaseState> TerminalStates { get; } = new HashSet<CaseState>
    {
        CaseState.Completed, CaseState.Rejected, CaseState.Returned, CaseState.Cancelled,
    };

    private static readonly Dictionary<CaseState, CaseState[]> Edges = new()
    {
        [CaseState.Draft] = [CaseState.Submitted, CaseState.Cancelled],
        [CaseState.Submitted] = [CaseState.Received, CaseState.AwaitingSupplement, CaseState.Rejected],
        [CaseState.Received] = [CaseState.Verifying],
        [CaseState.Verifying] = [CaseState.Published, CaseState.PendingLeaderApproval, CaseState.AwaitingSupplement, CaseState.Rejected],

        // CẦN CHỐT: CC-120 — lãnh đạo trả lại (verifying) và từ chối trực tiếp (rejected) đều vẽ trong sơ đồ.
        [CaseState.PendingLeaderApproval] = [CaseState.Published, CaseState.Verifying, CaseState.Rejected],

        // CẦN CHỐT: CC-122 — nộp bổ sung quay về nơi yêu cầu phát sinh (submitted hoặc verifying).
        [CaseState.AwaitingSupplement] = [CaseState.Verifying, CaseState.Submitted, CaseState.Returned],
        [CaseState.Published] = [CaseState.DepositHeld, CaseState.ContractSigning, CaseState.Cancelled],
        [CaseState.DepositHeld] = [CaseState.ContractSigning, CaseState.Cancelled],
        [CaseState.ContractSigning] = [CaseState.Registering],
        [CaseState.Registering] = [CaseState.Completed, CaseState.Rejected],

        // CẦN CHỐT: CC-121 — gỡ tạm dừng về trạng thái trước đó (lấy từ case_state_history), nên mọi trạng thái mở
        // khác suspended đều là đích hợp lệ; cộng thêm rejected.
        [CaseState.Suspended] =
        [
            CaseState.Submitted, CaseState.Received, CaseState.Verifying, CaseState.PendingLeaderApproval,
            CaseState.AwaitingSupplement, CaseState.Published, CaseState.DepositHeld, CaseState.ContractSigning,
            CaseState.Registering, CaseState.Rejected,
        ],
    };

    /// <summary>Hồ sơ đang mở (không nháp, không đóng).</summary>
    public static bool IsOpen(CaseState state) => OpenStates.Contains(state) || state == CaseState.Suspended;

    /// <summary>Trạng thái đóng.</summary>
    public static bool IsTerminal(CaseState state) => TerminalStates.Contains(state);

    /// <summary>Cạnh from → to có trong bảng chuyển trạng thái, không xét hình thức giao dịch.</summary>
    public static bool CanTransition(CaseState from, CaseState to)
    {
        if (to == CaseState.Suspended)
        {
            return OpenStates.Contains(from);
        }

        return Edges.TryGetValue(from, out var targets) && targets.Contains(to);
    }

    /// <summary>
    /// Cạnh hợp lệ với hình thức giao dịch: chỉ transfer đi qua deposit_held (chk_case_publish_listing, BR-088).
    /// </summary>
    public static bool CanTransition(CaseType caseType, CaseState from, CaseState to) =>
        CanTransition(from, to)
        && !(caseType != CaseType.Transfer && (to == CaseState.DepositHeld || from == CaseState.DepositHeld));

    /// <summary>Danh sách đích hợp lệ từ một trạng thái (để kiểm thử đủ mọi cặp).</summary>
    public static IReadOnlyList<CaseState> Targets(CaseState from) =>
        [.. Enum.GetValues<CaseState>().Where(to => CanTransition(from, to))];

    /// <summary>
    /// Bước hiển thị 1–8 (chk_case_step). Trạng thái chờ, tạm dừng và đóng giữ nguyên bước hiện tại.
    /// </summary>
    public static int StepNo(CaseState state, int currentStep) => state switch
    {
        CaseState.Draft => 1,
        CaseState.Submitted or CaseState.Received => 2,
        CaseState.Verifying or CaseState.PendingLeaderApproval => 3,
        CaseState.Published => 4,
        CaseState.DepositHeld => 5,
        CaseState.ContractSigning => 6,
        CaseState.Registering => 7,
        CaseState.Completed => 8,
        _ => currentStep,
    };

    /// <summary>Tên bước hiển thị cho công dân.</summary>
    public static string StepLabel(int stepNo) => stepNo switch
    {
        1 => "Khai hồ sơ",
        2 => "Tiếp nhận hồ sơ",
        3 => "Xác thực pháp lý",
        4 => "Công bố trên sàn",
        5 => "Đặt cọc",
        6 => "Công chứng hợp đồng",
        7 => "Đăng bộ, sang tên",
        8 => "Hoàn tất",
        _ => string.Empty,
    };

    /// <summary>Tạm dừng đếm thời hạn (BR-052, BR-053).</summary>
    public static bool PausesSla(CaseState state) => state is CaseState.AwaitingSupplement or CaseState.Suspended;
}
