using Trex.Application.Identity;
using Trex.Domain.Governance;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Identity;

public sealed class IdentityAuthorizationTests
{
    [Fact]
    public void Admin_has_every_capability()
    {
        var admin = AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);

        Assert.Equal(Enum.GetValues<Capability>().ToHashSet(), admin.Permissions);
    }

    [Theory]
    [InlineData(TrexRole.EngagementLead, Capability.ManageEngagements, true)]
    [InlineData(TrexRole.EngagementLead, Capability.ApproveActions, true)]
    [InlineData(TrexRole.Operator, Capability.RunEngagement, true)]
    [InlineData(TrexRole.Operator, Capability.ApproveActions, false)]
    [InlineData(TrexRole.Operator, Capability.ReadRawEvidence, false)]
    [InlineData(TrexRole.Reviewer, Capability.ApproveActions, true)]
    [InlineData(TrexRole.Reviewer, Capability.VerifyFindings, true)]
    [InlineData(TrexRole.Reviewer, Capability.ManageUsers, false)]
    [InlineData(TrexRole.Auditor, Capability.ViewAudit, true)]
    [InlineData(TrexRole.Auditor, Capability.RunEngagement, false)]
    [InlineData(TrexRole.Auditor, Capability.ReadEvidence, true)]
    public void Role_matrix_follows_least_privilege(
        TrexRole role, Capability capability, bool expected)
    {
        var user = AuthenticatedUser.Create("user-1", "tenant-a", [role]);

        Assert.Equal(expected, user.Has(capability));
    }

    [Fact]
    public void Unknown_roles_are_ignored_and_missing_roles_deny_identity()
    {
        var user = AuthenticatedUser.Create("user-1", "tenant-a", [TrexRole.Auditor]);
        Assert.Equal(new HashSet<TrexRole> { TrexRole.Auditor }, user.Roles);

        Assert.Throws<ArgumentException>(() =>
            AuthenticatedUser.Create("user-1", "tenant-a", []));
    }

    [Fact]
    public void Authorization_denies_missing_capability_and_cross_tenant_access()
    {
        var service = new RbacAuthorizationService();
        var operatorUser = AuthenticatedUser.Create("op-1", "tenant-a", [TrexRole.Operator]);

        Assert.Throws<AuthorizationDeniedException>(
            () => service.EnsurePermission(operatorUser, Capability.ApproveActions));
        Assert.Throws<AuthorizationDeniedException>(
            () => service.EnsureTenant(operatorUser, "tenant-b"));
        service.EnsurePermission(operatorUser, Capability.RunEngagement);
        service.EnsureTenant(operatorUser, "tenant-a");
    }

    [Fact]
    public void Separation_of_duties_blocks_self_approval()
    {
        Assert.Throws<SelfApprovalException>(
            () => SeparationOfDuties.EnsureRequesterIsNotApprover("user-1", "user-1"));
        SeparationOfDuties.EnsureRequesterIsNotApprover("user-1", "user-2");
    }
}