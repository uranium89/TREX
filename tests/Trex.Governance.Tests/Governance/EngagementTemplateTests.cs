using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class EngagementTemplateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_records_only_non_authorizing_defaults()
    {
        var template = EngagementTemplate.Create(
            "tenant-a",
            "Web app baseline",
            Modes(),
            TemplateBudget.Create(100, 50000, TimeSpan.FromHours(2)),
            [RateLimit.Create("requests", 30, TimeSpan.FromMinutes(1))],
            ["http-baseline", "tls-scan"],
            "human-1",
            Now);

        Assert.Equal(1, template.Version);
        Assert.Equal(0, template.Revision);
        Assert.Equal(ApprovalMode.RequireApproval, template.ActionPolicyDefaults[ActionClass.Destructive]);
        Assert.Equal(100, template.Budget!.MaxActions);
        Assert.Equal(["http-baseline", "tls-scan"], template.ToolProfiles);
        Assert.Equal("human-1", template.CreatedBy);
    }

    [Fact]
    public void Update_creates_a_new_version_and_preserves_creation_metadata()
    {
        var template = EngageTemplate();
        var updated = template.Update(
            "Web app baseline v2",
            Modes(),
            null,
            [],
            ["http-baseline"],
            "human-2",
            Now.AddMinutes(1));

        Assert.Equal(2, updated.Version);
        Assert.Equal(1, updated.Revision);
        Assert.Equal(template.Id, updated.Id);
        Assert.Equal(template.CreatedBy, updated.CreatedBy);
        Assert.Equal("human-2", updated.UpdatedBy);
        Assert.Equal(1, template.Version);
    }

    [Fact]
    public void Missing_action_class_is_rejected()
    {
        var modes = Modes();
        modes.Remove(ActionClass.Destructive);

        Assert.Throws<ArgumentException>(
            () => EngagementTemplate.Create(
                "tenant-a", "bad", modes, null, [], [], "human-1", Now));
    }

    [Theory]
    [InlineData("password=hunter2")]
    [InlineData("../../etc/passwd")]
    [InlineData("token:abc")]
    [InlineData("has space")]
    [InlineData("")]
    public void Credential_like_or_path_tool_profiles_are_rejected(string profile)
    {
        Assert.Throws<ArgumentException>(
            () => EngagementTemplate.Create(
                "tenant-a",
                "bad",
                Modes(),
                null,
                [],
                [profile],
                "human-1",
                Now));
    }

    [Fact]
    public void Duplicate_tool_profiles_and_rate_limits_are_rejected()
    {
        Assert.Throws<ArgumentException>(
            () => EngagementTemplate.Create(
                "tenant-a", "bad", Modes(), null, [], ["http", "http"], "human-1", Now));

        Assert.Throws<ArgumentException>(
            () => EngagementTemplate.Create(
                "tenant-a",
                "bad",
                Modes(),
                null,
                [
                    RateLimit.Create("actions", 10, TimeSpan.FromMinutes(1)),
                    RateLimit.Create("Actions", 20, TimeSpan.FromMinutes(5))
                ],
                [],
                "human-1",
                Now));
    }

    [Fact]
    public void Invalid_budget_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TemplateBudget.Create(0, 10, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TemplateBudget.Create(10, 0, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TemplateBudget.Create(10, 10, TimeSpan.Zero));
    }

    private static EngagementTemplate EngageTemplate() =>
        EngagementTemplate.Create(
            "tenant-a",
            "Web app baseline",
            Modes(),
            TemplateBudget.Create(100, 50000, TimeSpan.FromHours(2)),
            [RateLimit.Create("requests", 30, TimeSpan.FromMinutes(1))],
            ["http-baseline"],
            "human-1",
            Now);

    private static Dictionary<ActionClass, ApprovalMode> Modes() => new()
    {
        [ActionClass.Passive] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
        [ActionClass.Destructive] = ApprovalMode.RequireApproval
    };
}