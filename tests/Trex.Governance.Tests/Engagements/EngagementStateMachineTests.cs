using Trex.Domain.Engagements;

namespace Trex.Governance.Tests.Engagements;

public sealed class EngagementStateMachineTests
{
    private static readonly (EngagementState From, EngagementTransitionKind Kind, EngagementState To)[] Expected =
    [
        (EngagementState.Draft, EngagementTransitionKind.SubmitForApproval, EngagementState.PendingApproval),
        (EngagementState.Draft, EngagementTransitionKind.Abort, EngagementState.Aborted),
        (EngagementState.PendingApproval, EngagementTransitionKind.Approve, EngagementState.Approved),
        (EngagementState.PendingApproval, EngagementTransitionKind.ReturnForChanges, EngagementState.Draft),
        (EngagementState.PendingApproval, EngagementTransitionKind.Abort, EngagementState.Aborted),
        (EngagementState.Approved, EngagementTransitionKind.Start, EngagementState.Running),
        (EngagementState.Approved, EngagementTransitionKind.Abort, EngagementState.Aborted),
        (EngagementState.Running, EngagementTransitionKind.Pause, EngagementState.Paused),
        (EngagementState.Running, EngagementTransitionKind.Complete, EngagementState.Completed),
        (EngagementState.Running, EngagementTransitionKind.Abort, EngagementState.Aborted),
        (EngagementState.Paused, EngagementTransitionKind.Resume, EngagementState.Running),
        (EngagementState.Paused, EngagementTransitionKind.Complete, EngagementState.Completed),
        (EngagementState.Paused, EngagementTransitionKind.Abort, EngagementState.Aborted)
    ];

    [Theory]
    [MemberData(nameof(AllowedTransitions))]
    public void Documented_transitions_have_the_expected_target(
        EngagementState from,
        EngagementTransitionKind kind,
        EngagementState expected)
    {
        Assert.True(EngagementStateMachine.TryGetTarget(from, kind, out var target));
        Assert.Equal(expected, target);
    }

    [Fact]
    public void Every_state_and_kind_pair_that_is_not_documented_is_rejected()
    {
        var allowed = Expected
            .Select(item => (item.From, item.Kind))
            .ToHashSet();

        foreach (var state in Enum.GetValues<EngagementState>())
        {
            foreach (var kind in Enum.GetValues<EngagementTransitionKind>())
            {
                if (allowed.Contains((state, kind)))
                {
                    continue;
                }

                Assert.False(EngagementStateMachine.TryGetTarget(state, kind, out _));
                Assert.Throws<InvalidEngagementTransitionException>(
                    () => EngagementStateMachine.TargetOrThrow(state, kind));
            }
        }
    }

    [Fact]
    public void Completed_and_aborted_are_terminal()
    {
        Assert.True(EngagementStateMachine.IsTerminal(EngagementState.Completed));
        Assert.True(EngagementStateMachine.IsTerminal(EngagementState.Aborted));
        Assert.False(EngagementStateMachine.IsTerminal(EngagementState.Running));

        Assert.Empty(EngagementStateMachine.AllowedKinds(EngagementState.Completed));
        Assert.Empty(EngagementStateMachine.AllowedKinds(EngagementState.Aborted));
    }

    public static TheoryData<EngagementState, EngagementTransitionKind, EngagementState> AllowedTransitions()
    {
        var data = new TheoryData<EngagementState, EngagementTransitionKind, EngagementState>();
        foreach (var (from, kind, to) in Expected)
        {
            data.Add(from, kind, to);
        }

        return data;
    }
}