using Trex.Domain.Audit;
using Trex.Domain.Engagements;

namespace Trex.Governance.Tests.Engagements;

public sealed class EngagementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_starts_in_draft_with_no_transitions()
    {
        var engagement = Create();

        Assert.Equal(EngagementState.Draft, engagement.State);
        Assert.Equal(0, engagement.Version);
        Assert.Empty(engagement.Transitions);
        Assert.Equal("tenant-a", engagement.TenantId);
    }

    [Fact]
    public void Full_lifecycle_is_accepted_and_records_actor_time_and_correlation()
    {
        var engagement = Create();
        var authorization = new TestAuthorization(Now.AddMinutes(-1), Now.AddHours(1));

        var submit = Apply(engagement, EngagementTransitionKind.SubmitForApproval, 1);
        var approve = Apply(engagement, EngagementTransitionKind.Approve, 2);
        var start = Apply(engagement, EngagementTransitionKind.Start, 3, authorization);
        var pause = Apply(engagement, EngagementTransitionKind.Pause, 4);
        var resume = Apply(engagement, EngagementTransitionKind.Resume, 5, authorization);
        var complete = Apply(engagement, EngagementTransitionKind.Complete, 6);

        Assert.Equal(EngagementState.Completed, engagement.State);
        Assert.Equal(6, engagement.Version);
        Assert.Equal(6, engagement.Transitions.Count);
        Assert.Equal(EngagementState.Approved, start.From);
        Assert.Equal(EngagementState.Running, start.To);
        Assert.Equal("human-1", submit.ActorId);
        Assert.Equal(AuditActorCategory.Human, submit.ActorCategory);
        Assert.Equal($"corr-{submit.Version}", submit.CorrelationId);
        Assert.Equal(Now.AddMinutes(submit.Version), submit.OccurredAtUtc);
        Assert.Equal(EngagementState.Paused, resume.From);
        Assert.Equal(EngagementState.Completed, complete.To);
    }

    [Fact]
    public void Start_without_authorization_is_rejected_and_state_is_unchanged()
    {
        var engagement = Create();
        Apply(engagement, EngagementTransitionKind.SubmitForApproval);
        Apply(engagement, EngagementTransitionKind.Approve);

        var exception = Assert.Throws<AuthorizationMissingException>(
            () => Apply(engagement, EngagementTransitionKind.Start));

        Assert.Contains("approved Rules of Engagement", exception.Message);
        Assert.Equal(EngagementState.Approved, engagement.State);
        Assert.Equal(2, engagement.Version);
    }

    [Fact]
    public void Start_with_expired_or_future_authorization_is_rejected()
    {
        var engagement = Create();
        Apply(engagement, EngagementTransitionKind.SubmitForApproval);
        Apply(engagement, EngagementTransitionKind.Approve);

        Assert.Throws<AuthorizationMissingException>(
            () => Apply(
                engagement,
                EngagementTransitionKind.Start,
                authorization: new TestAuthorization(Now.AddHours(-2), Now.AddHours(-1))));

        Assert.Throws<AuthorizationMissingException>(
            () => Apply(
                engagement,
                EngagementTransitionKind.Start,
                authorization: new TestAuthorization(Now.AddHours(1), Now.AddHours(2))));

        Assert.Equal(EngagementState.Approved, engagement.State);
    }

    [Fact]
    public void Resume_also_requires_current_authorization()
    {
        var engagement = Create();
        var authorization = new TestAuthorization(Now.AddMinutes(-1), Now.AddHours(1));
        Apply(engagement, EngagementTransitionKind.SubmitForApproval);
        Apply(engagement, EngagementTransitionKind.Approve);
        Apply(engagement, EngagementTransitionKind.Start, authorization: authorization);
        Apply(engagement, EngagementTransitionKind.Pause);

        Assert.Throws<AuthorizationMissingException>(
            () => Apply(engagement, EngagementTransitionKind.Resume));

        Assert.Equal(EngagementState.Paused, engagement.State);
    }

    [Theory]
    [InlineData(EngagementState.Completed)]
    [InlineData(EngagementState.Aborted)]
    public void Terminal_states_reject_every_action(EngagementState terminal)
    {
        var engagement = Engagement.Rehydrate(
            "tenant-a", Guid.NewGuid(), "terminal", terminal, Now, Now, "human-1", 5);

        foreach (var kind in Enum.GetValues<EngagementTransitionKind>())
        {
            Assert.Throws<InvalidEngagementTransitionException>(
                () => Apply(engagement, kind, authorization: new TestAuthorization(Now.AddHours(-1), Now.AddHours(1))));
        }

        Assert.Equal(terminal, engagement.State);
        Assert.Equal(5, engagement.Version);
    }

    [Fact]
    public void Repeated_transition_is_rejected_without_mutation()
    {
        var engagement = Create();
        Apply(engagement, EngagementTransitionKind.SubmitForApproval);

        Assert.Throws<InvalidEngagementTransitionException>(
            () => Apply(engagement, EngagementTransitionKind.SubmitForApproval));

        Assert.Equal(EngagementState.PendingApproval, engagement.State);
        Assert.Equal(1, engagement.Version);
    }

    [Fact]
    public void Abort_is_accepted_while_running()
    {
        var engagement = Create();
        var authorization = new TestAuthorization(Now.AddHours(-1), Now.AddHours(1));
        Apply(engagement, EngagementTransitionKind.SubmitForApproval);
        Apply(engagement, EngagementTransitionKind.Approve);
        Apply(engagement, EngagementTransitionKind.Start, authorization: authorization);

        Apply(engagement, EngagementTransitionKind.Abort, reason: "operator stop");

        Assert.Equal(EngagementState.Aborted, engagement.State);
        Assert.Equal("operator stop", engagement.Transitions[^1].Reason);
    }

    [Fact]
    public void Randomized_action_sequences_never_escape_the_state_machine()
    {
        var random = new Random(20261211);
        var authorization = new TestAuthorization(Now.AddHours(-1), Now.AddHours(1));

        for (var run = 0; run < 100; run++)
        {
            var engagement = Create();
            var applied = 0;

            for (var step = 0; step < 40; step++)
            {
                var kind = (EngagementTransitionKind)random.Next(0, Enum.GetValues<EngagementTransitionKind>().Length);
                var previousState = engagement.State;
                var previousVersion = engagement.Version;
                var allowed = EngagementStateMachine.TryGetTarget(previousState, kind, out var expected);

                try
                {
                    Apply(engagement, kind, authorization: authorization);

                    Assert.True(allowed, $"Accepted an undocumented transition {previousState} -> {kind}.");
                    Assert.Equal(expected, engagement.State);
                    Assert.Equal(previousVersion + 1, engagement.Version);
                    applied++;
                }
                catch (InvalidEngagementTransitionException)
                {
                    Assert.False(allowed, $"Rejected a documented transition {previousState} -> {kind}.");
                    Assert.Equal(previousState, engagement.State);
                    Assert.Equal(previousVersion, engagement.Version);
                }
            }

            Assert.Equal(applied, engagement.Version);
        }
    }

    private static Engagement Create() =>
        Engagement.Create("tenant-a", "lab assessment", "human-1", AuditActorCategory.Human, Now, "corr-0");

    private static EngagementTransitionRecord Apply(
        Engagement engagement,
        EngagementTransitionKind kind,
        int? minute = null,
        IEngagementAuthorization? authorization = null,
        string? reason = null)
    {
        var offset = minute ?? (int)engagement.Version + 1;
        return engagement.Apply(
            kind,
            "human-1",
            AuditActorCategory.Human,
            Now.AddMinutes(offset),
            $"corr-{offset}",
            reason,
            authorization);
    }

    private sealed class TestAuthorization(DateTimeOffset from, DateTimeOffset until) : IEngagementAuthorization
    {
        public string AuthorizationReference => "roe-test";

        public bool IsValidAt(DateTimeOffset instant) => instant >= from && instant <= until;
    }
}