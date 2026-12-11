using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class StopStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    [Fact]
    public void Engagement_stop_records_actor_reason_and_revision()
    {
        var state = StopState.Create(
            "tenant-a", StopScope.Engagement, EngagementId,
            "human-1", AuditActorCategory.Human, "operator abort", Now);

        Assert.True(state.IsStopped);
        Assert.Equal("operator abort", state.Reason);
        Assert.Equal("human-1", state.StoppedBy);
        Assert.Equal(AuditActorCategory.Human, state.StoppedByCategory);
        Assert.Equal(Now, state.StoppedAtUtc);
        Assert.Equal(1, state.Revision);
    }

    [Fact]
    public void Global_stop_requires_empty_engagement_and_engagement_stop_requires_one()
    {
        Assert.Throws<ArgumentException>(
            () => StopState.Create(
                StopState.GlobalTenantId, StopScope.Global, EngagementId,
                "human-1", AuditActorCategory.Human, "global", Now));
        Assert.Throws<ArgumentException>(
            () => StopState.Create(
                "tenant-a", StopScope.Engagement, Guid.Empty,
                "human-1", AuditActorCategory.Human, "engagement", Now));
    }

    [Theory]
    [InlineData(AuditActorCategory.Model)]
    [InlineData(AuditActorCategory.Rule)]
    public void Model_and_rule_actors_cannot_stop(AuditActorCategory category)
    {
        Assert.Throws<StopAuthorizationException>(
            () => StopState.Create(
                "tenant-a", StopScope.Engagement, EngagementId,
                "model-1", category, "model says stop", Now));
    }

    [Fact]
    public void System_actor_can_stop_for_expiry()
    {
        var state = StopState.Create(
            "tenant-a", StopScope.Engagement, EngagementId,
            "system:roe-expiry", AuditActorCategory.System, "window expired", Now);

        Assert.True(state.IsStopped);
    }

    [Fact]
    public void Repeated_stop_remains_stopped_and_increments_revision()
    {
        var state = StopState.Create(
            "tenant-a", StopScope.Engagement, EngagementId,
            "human-1", AuditActorCategory.Human, "first", Now);

        state.Stop("human-2", AuditActorCategory.Human, "second", Now.AddMinutes(1));

        Assert.True(state.IsStopped);
        Assert.Equal("second", state.Reason);
        Assert.Equal(2, state.Revision);
    }

    [Theory]
    [InlineData(AuditActorCategory.Model)]
    [InlineData(AuditActorCategory.Rule)]
    [InlineData(AuditActorCategory.System)]
    public void Only_humans_can_clear(AuditActorCategory category)
    {
        var state = StopState.Create(
            "tenant-a", StopScope.Engagement, EngagementId,
            "human-1", AuditActorCategory.Human, "stop", Now);

        Assert.Throws<StopAuthorizationException>(
            () => state.Clear("worker-1", category, Now.AddMinutes(1)));
        Assert.True(state.IsStopped);
    }

    [Fact]
    public void Human_clear_records_clear_metadata()
    {
        var state = StopState.Create(
            "tenant-a", StopScope.Engagement, EngagementId,
            "human-1", AuditActorCategory.Human, "stop", Now);

        state.Clear("human-2", AuditActorCategory.Human, Now.AddMinutes(1));

        Assert.False(state.IsStopped);
        Assert.Equal("human-2", state.ClearedBy);
        Assert.Equal(Now.AddMinutes(1), state.ClearedAtUtc);
        Assert.Equal(2, state.Revision);
    }

    [Fact]
    public void Clearing_an_inactive_stop_is_rejected()
    {
        var state = StopState.Create(
            "tenant-a", StopScope.Engagement, EngagementId,
            "human-1", AuditActorCategory.Human, "stop", Now);
        state.Clear("human-2", AuditActorCategory.Human, Now.AddMinutes(1));

        Assert.Throws<StopAuthorizationException>(
            () => state.Clear("human-2", AuditActorCategory.Human, Now.AddMinutes(2)));
    }
}