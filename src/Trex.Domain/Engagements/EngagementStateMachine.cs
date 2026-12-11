namespace Trex.Domain.Engagements;

/// <summary>
/// The single source of truth for lifecycle transitions. Persistence and UI state are never
/// authoritative; an action is accepted only if this table contains it.
/// </summary>
public static class EngagementStateMachine
{
    private static readonly Dictionary<(EngagementState From, EngagementTransitionKind Kind), EngagementState>
        Transitions = new()
        {
            [(EngagementState.Draft, EngagementTransitionKind.SubmitForApproval)] = EngagementState.PendingApproval,
            [(EngagementState.Draft, EngagementTransitionKind.Abort)] = EngagementState.Aborted,
            [(EngagementState.PendingApproval, EngagementTransitionKind.Approve)] = EngagementState.Approved,
            [(EngagementState.PendingApproval, EngagementTransitionKind.ReturnForChanges)] = EngagementState.Draft,
            [(EngagementState.PendingApproval, EngagementTransitionKind.Abort)] = EngagementState.Aborted,
            [(EngagementState.Approved, EngagementTransitionKind.Start)] = EngagementState.Running,
            [(EngagementState.Approved, EngagementTransitionKind.Abort)] = EngagementState.Aborted,
            [(EngagementState.Running, EngagementTransitionKind.Pause)] = EngagementState.Paused,
            [(EngagementState.Running, EngagementTransitionKind.Complete)] = EngagementState.Completed,
            [(EngagementState.Running, EngagementTransitionKind.Abort)] = EngagementState.Aborted,
            [(EngagementState.Paused, EngagementTransitionKind.Resume)] = EngagementState.Running,
            [(EngagementState.Paused, EngagementTransitionKind.Complete)] = EngagementState.Completed,
            [(EngagementState.Paused, EngagementTransitionKind.Abort)] = EngagementState.Aborted
        };

    public static IReadOnlyCollection<EngagementTransitionKind> AllowedKinds(EngagementState state) =>
        Transitions
            .Where(transition => transition.Key.From == state)
            .Select(transition => transition.Key.Kind)
            .Order()
            .ToArray();

    public static bool TryGetTarget(
        EngagementState from,
        EngagementTransitionKind kind,
        out EngagementState target) =>
        Transitions.TryGetValue((from, kind), out target);

    public static EngagementState TargetOrThrow(EngagementState from, EngagementTransitionKind kind)
    {
        if (TryGetTarget(from, kind, out var target))
        {
            return target;
        }

        throw new InvalidEngagementTransitionException(from, kind);
    }

    public static bool IsTerminal(EngagementState state) =>
        state is EngagementState.Completed or EngagementState.Aborted;
}