using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>
/// Đủ mọi cặp (from, to) của 15 trạng thái case_state: cặp nằm trong bảng chuyển trạng thái chương 01 mục 3.2 thì
/// hợp lệ, mọi cặp khác không hợp lệ. Danh sách kỳ vọng viết tay theo chương 01, không sinh từ mã.
/// </summary>
public sealed class CaseStateMachineTests
{
    private static readonly string[] OpenStates =
        ["submitted", "received", "verifying", "pending_leader_approval", "awaiting_supplement", "published", "deposit_held", "contract_signing", "registering"];

    private static readonly HashSet<string> Expected = BuildExpected();

    private static HashSet<string> BuildExpected()
    {
        var edges = new HashSet<string>(StringComparer.Ordinal)
        {
            "draft>submitted", "draft>cancelled",
            "submitted>received", "submitted>awaiting_supplement", "submitted>rejected",
            "received>verifying",
            "verifying>published", "verifying>pending_leader_approval", "verifying>awaiting_supplement", "verifying>rejected",
            "pending_leader_approval>published", "pending_leader_approval>verifying", "pending_leader_approval>rejected",
            "awaiting_supplement>verifying", "awaiting_supplement>submitted", "awaiting_supplement>returned",
            "published>deposit_held", "published>contract_signing", "published>cancelled",
            "deposit_held>contract_signing", "deposit_held>cancelled",
            "contract_signing>registering",
            "registering>completed", "registering>rejected",
            "suspended>rejected",
        };
        foreach (var s in OpenStates)
        {
            edges.Add(s + ">suspended");
            edges.Add("suspended>" + s);
        }

        return edges;
    }

    public static TheoryData<CaseState, CaseState> AllPairs()
    {
        var data = new TheoryData<CaseState, CaseState>();
        foreach (var from in Enum.GetValues<CaseState>())
        {
            foreach (var to in Enum.GetValues<CaseState>())
            {
                data.Add(from, to);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void CanTransition_MatchesChapter01Table(CaseState from, CaseState to)
    {
        var key = EnumText.Of(from) + ">" + EnumText.Of(to);
        Assert.Equal(Expected.Contains(key), CaseStateMachine.CanTransition(from, to));
    }

    [Fact]
    public void Enum_HasExactly15States() => Assert.Equal(15, Enum.GetValues<CaseState>().Length);

    [Theory]
    [InlineData(CaseState.Completed)]
    [InlineData(CaseState.Rejected)]
    [InlineData(CaseState.Returned)]
    [InlineData(CaseState.Cancelled)]
    public void TerminalStates_HaveNoOutgoingEdge(CaseState terminal)
    {
        Assert.Empty(CaseStateMachine.Targets(terminal));
        Assert.True(CaseStateMachine.IsTerminal(terminal));
    }

    [Fact]
    public void RejectedAndReturned_AreDistinctTargets()
    {
        Assert.True(CaseStateMachine.CanTransition(CaseState.Verifying, CaseState.Rejected));
        Assert.False(CaseStateMachine.CanTransition(CaseState.Verifying, CaseState.Returned));
        Assert.True(CaseStateMachine.CanTransition(CaseState.AwaitingSupplement, CaseState.Returned));
        Assert.False(CaseStateMachine.CanTransition(CaseState.AwaitingSupplement, CaseState.Rejected));
    }

    [Theory]
    [InlineData(CaseType.Gift)]
    [InlineData(CaseType.Mortgage)]
    [InlineData(CaseType.Inheritance)]
    [InlineData(CaseType.Lease)]
    public void DepositHeld_OnlyForTransfer(CaseType type)
    {
        Assert.False(CaseStateMachine.CanTransition(type, CaseState.Published, CaseState.DepositHeld));
        Assert.True(CaseStateMachine.CanTransition(CaseType.Transfer, CaseState.Published, CaseState.DepositHeld));
        Assert.True(CaseStateMachine.CanTransition(type, CaseState.Published, CaseState.ContractSigning));
    }

    [Fact]
    public void Draft_CannotBeSuspended() => Assert.False(CaseStateMachine.CanTransition(CaseState.Draft, CaseState.Suspended));

    [Theory]
    [InlineData(CaseState.AwaitingSupplement, true)]
    [InlineData(CaseState.Suspended, true)]
    [InlineData(CaseState.Verifying, false)]
    public void PausesSla(CaseState state, bool expected) => Assert.Equal(expected, CaseStateMachine.PausesSla(state));

    [Theory]
    [InlineData(CaseState.Draft, 1)]
    [InlineData(CaseState.Submitted, 2)]
    [InlineData(CaseState.Verifying, 3)]
    [InlineData(CaseState.Published, 4)]
    [InlineData(CaseState.Completed, 8)]
    [InlineData(CaseState.Suspended, 3)]
    [InlineData(CaseState.Rejected, 3)]
    public void StepNo_KeepsCurrentStepForWaitingStates(CaseState state, int expected) =>
        Assert.Equal(expected, CaseStateMachine.StepNo(state, 3));
}
