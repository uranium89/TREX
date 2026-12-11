using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class ActionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_requires_every_action_class_and_starts_at_version_one()
    {
        var policy = ActionPolicy.Create("tenant-a", Guid.NewGuid(), Modes(), Now, "human-1");

        Assert.Equal(1, policy.Version);
        Assert.Equal(0, policy.Revision);
        Assert.Equal(ApprovalMode.AutoAllow, policy.ModeFor(ActionClass.Passive));
        Assert.Equal(ApprovalMode.RequireApproval, policy.ModeFor(ActionClass.Destructive));
    }

    [Fact]
    public void Missing_action_class_is_rejected()
    {
        var modes = new Dictionary<ActionClass, ApprovalMode>
        {
            [ActionClass.Passive] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval
        };

        Assert.Throws<ArgumentException>(
            () => ActionPolicy.Create("tenant-a", Guid.NewGuid(), modes, Now, "human-1"));
    }

    [Fact]
    public void Unknown_action_class_is_rejected()
    {
        var modes = Modes();
        modes[(ActionClass)99] = ApprovalMode.AutoAllow;

        Assert.Throws<ArgumentException>(
            () => ActionPolicy.Create("tenant-a", Guid.NewGuid(), modes, Now, "human-1"));
    }

    [Fact]
    public void Update_creates_a_new_version_and_increments_revision()
    {
        var policy = ActionPolicy.Create("tenant-a", Guid.NewGuid(), Modes(), Now, "human-1");
        var updated = policy.Update(
            new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveIntrusive] = ApprovalMode.Forbid,
                [ActionClass.Destructive] = ApprovalMode.Forbid
            },
            Now.AddMinutes(1),
            "human-2");

        Assert.Equal(2, updated.Version);
        Assert.Equal(1, updated.Revision);
        Assert.Equal(policy.EngagementId, updated.EngagementId);
        Assert.Equal(ApprovalMode.Forbid, updated.ModeFor(ActionClass.ActiveIntrusive));
        Assert.Equal(ApprovalMode.RequireApproval, policy.ModeFor(ActionClass.ActiveIntrusive));
    }

    [Fact]
    public void Unknown_lookup_fails_closed()
    {
        var policy = ActionPolicy.Create("tenant-a", Guid.NewGuid(), Modes(), Now, "human-1");

        Assert.Equal(ApprovalMode.Forbid, policy.ModeFor((ActionClass)99));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("")]
    public void Missing_tenant_or_actor_is_rejected(string value)
    {
        Assert.Throws<ArgumentException>(
            () => ActionPolicy.Create(value, Guid.NewGuid(), Modes(), Now, "human-1"));
        Assert.Throws<ArgumentException>(
            () => ActionPolicy.Create("tenant-a", Guid.NewGuid(), Modes(), Now, value));
    }

    private static Dictionary<ActionClass, ApprovalMode> Modes() => new()
    {
        [ActionClass.Passive] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
        [ActionClass.Destructive] = ApprovalMode.RequireApproval
    };
}