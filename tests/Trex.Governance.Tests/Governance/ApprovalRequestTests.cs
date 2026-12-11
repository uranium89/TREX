using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class ApprovalRequestTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_starts_pending_and_normalizes_the_target()
    {
        var approval = Create();

        Assert.Equal(ApprovalStatus.Pending, approval.Status);
        Assert.Equal("app.lab.example", approval.TargetHost);
        Assert.Equal(443, approval.TargetPort);
        Assert.Equal("human-1", approval.RequestedBy);
        Assert.Equal(0, approval.Revision);
        Assert.False(approval.IsUsableAt(Now));
    }

    [Fact]
    public void Human_other_than_requester_can_approve()
    {
        var approval = Create();

        approval.Approve("reviewer-1", AuditActorCategory.Human, Now, "looks good");

        Assert.Equal(ApprovalStatus.Approved, approval.Status);
        Assert.Equal("reviewer-1", approval.DecidedBy);
        Assert.Equal("looks good", approval.DecisionReason);
        Assert.Equal(1, approval.Revision);
        Assert.True(approval.IsUsableAt(Now));
    }

    [Fact]
    public void Self_approval_is_rejected()
    {
        var approval = Create();

        var exception = Assert.Throws<SelfApprovalException>(
            () => approval.Approve("human-1", AuditActorCategory.Human, Now, null));

        Assert.Equal("human-1", exception.ActorId);
        Assert.Equal(ApprovalStatus.Pending, approval.Status);
    }

    [Theory]
    [InlineData(AuditActorCategory.Rule)]
    [InlineData(AuditActorCategory.Model)]
    [InlineData(AuditActorCategory.System)]
    public void Non_human_actors_cannot_decide(AuditActorCategory category)
    {
        var approval = Create();

        Assert.Throws<InvalidApprovalStateException>(
            () => approval.Approve("rule-1", category, Now, null));
        Assert.Throws<InvalidApprovalStateException>(
            () => approval.Deny("rule-1", category, Now, null));
    }

    [Fact]
    public void Approval_cannot_be_decided_twice_or_after_expiry()
    {
        var approval = Create();
        approval.Approve("reviewer-1", AuditActorCategory.Human, Now, null);

        Assert.Throws<InvalidApprovalStateException>(
            () => approval.Approve("reviewer-2", AuditActorCategory.Human, Now, null));

        var expired = Create();
        Assert.Throws<InvalidApprovalStateException>(
            () => expired.Approve("reviewer-1", AuditActorCategory.Human, Now.AddHours(2), null));
    }

    [Fact]
    public void Consumption_is_single_use()
    {
        var approval = Create();
        approval.Approve("reviewer-1", AuditActorCategory.Human, Now, null);

        approval.Consume(Now.AddMinutes(1));

        Assert.Equal(ApprovalStatus.Consumed, approval.Status);
        Assert.False(approval.IsUsableAt(Now.AddMinutes(1)));
        Assert.Throws<InvalidApprovalStateException>(() => approval.Consume(Now.AddMinutes(2)));
    }

    [Fact]
    public void Expired_approval_cannot_be_consumed()
    {
        var approval = Create();
        approval.Approve("reviewer-1", AuditActorCategory.Human, Now, null);

        Assert.Throws<InvalidApprovalStateException>(
            () => approval.Consume(Now.AddHours(2)));
    }

    [Fact]
    public void Deny_records_the_decision()
    {
        var approval = Create();

        approval.Deny("reviewer-1", AuditActorCategory.Human, Now, "not justified");

        Assert.Equal(ApprovalStatus.Denied, approval.Status);
        Assert.Equal("not justified", approval.DecisionReason);
        Assert.False(approval.IsUsableAt(Now));
    }

    [Fact]
    public void Matching_requires_action_target_and_class()
    {
        var approval = Create();

        Assert.True(approval.Matches("http.get", ActionClass.ActiveRead, "APP.LAB.EXAMPLE", 443));
        Assert.False(approval.Matches("http.post", ActionClass.ActiveRead, "app.lab.example", 443));
        Assert.False(approval.Matches("http.get", ActionClass.Passive, "app.lab.example", 443));
        Assert.False(approval.Matches("http.get", ActionClass.ActiveRead, "other.lab.example", 443));
        Assert.False(approval.Matches("http.get", ActionClass.ActiveRead, "app.lab.example", 80));
    }

    [Fact]
    public void Invalid_expiry_and_target_are_rejected()
    {
        Assert.Throws<ArgumentException>(
            () => ApprovalRequest.Create(
                "tenant-a", Guid.NewGuid(), "http.get", ActionClass.ActiveRead,
                "app.lab.example", 443, "human-1", "reason", Now, Now));
        Assert.Throws<ArgumentException>(
            () => ApprovalRequest.Create(
                "tenant-a", Guid.NewGuid(), "http.get", ActionClass.ActiveRead,
                "https://app.lab.example", 443, "human-1", "reason", Now, Now.AddMinutes(5)));
    }

    private static ApprovalRequest Create() =>
        ApprovalRequest.Create(
            "tenant-a",
            Guid.NewGuid(),
            "http.get",
            ActionClass.ActiveRead,
            "app.lab.example",
            443,
            "human-1",
            "Verify the login page.",
            Now,
            Now.AddMinutes(30));
}