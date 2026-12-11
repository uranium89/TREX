using Trex.Application.Engagements;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Application.Identity;

public enum TrexRole
{
    Admin,
    EngagementLead,
    Operator,
    Reviewer,
    Auditor
}

public enum Capability
{
    ManageUsers,
    ManageTenants,
    ManageEngagements,
    RunEngagement,
    ApproveActions,
    VerifyFindings,
    ReadEvidence,
    ReadRawEvidence,
    ExportEvidence,
    ViewReports,
    ViewAudit,
    ManageIntegrations
}

public static class RoleCapabilities
{
    private static readonly Dictionary<TrexRole, IReadOnlySet<Capability>> Matrix =
        new Dictionary<TrexRole, IReadOnlySet<Capability>>
        {
            [TrexRole.Admin] = Enum.GetValues<Capability>().ToHashSet(),
            [TrexRole.EngagementLead] = new HashSet<Capability>
            {
                Capability.ManageEngagements,
                Capability.RunEngagement,
                Capability.ApproveActions,
                Capability.VerifyFindings,
                Capability.ReadEvidence,
                Capability.ExportEvidence,
                Capability.ViewReports,
                Capability.ViewAudit
            },
            [TrexRole.Operator] = new HashSet<Capability>
            {
                Capability.RunEngagement,
                Capability.ReadEvidence,
                Capability.ViewReports
            },
            [TrexRole.Reviewer] = new HashSet<Capability>
            {
                Capability.ApproveActions,
                Capability.VerifyFindings,
                Capability.ReadEvidence,
                Capability.ExportEvidence,
                Capability.ViewReports,
                Capability.ViewAudit
            },
            [TrexRole.Auditor] = new HashSet<Capability>
            {
                Capability.ReadEvidence,
                Capability.ExportEvidence,
                Capability.ViewReports,
                Capability.ViewAudit
            }
        };

    public static IReadOnlySet<Capability> For(TrexRole role) =>
        Matrix.TryGetValue(role, out var permissions)
            ? permissions
            : new HashSet<Capability>();

    public static bool Has(TrexRole role, Capability permission) =>
        For(role).Contains(permission);
}

/// <summary>
/// Trusted identity established from a validated OIDC token and server-side session. Roles
/// are mapped from IdP claims; unknown roles are ignored and no role means no access.
/// </summary>
public sealed record AuthenticatedUser
{
    private AuthenticatedUser(
        string subject,
        string tenantId,
        IReadOnlySet<TrexRole> roles,
        string? displayName,
        IReadOnlySet<Capability> permissions)
    {
        Subject = subject;
        TenantId = tenantId;
        Roles = roles;
        DisplayName = displayName;
        Permissions = permissions;
    }

    public string Subject { get; }

    public string TenantId { get; }

    public IReadOnlySet<TrexRole> Roles { get; }

    public string? DisplayName { get; }

    public IReadOnlySet<Capability> Permissions { get; }

    public ActorContext Actor => new(Subject, AuditActorCategory.Human);

    public bool Has(Capability permission) => Permissions.Contains(permission);

    public static AuthenticatedUser Create(
        string subject,
        string tenantId,
        IEnumerable<TrexRole> roles,
        string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject, nameof(subject));
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));

        var distinctRoles = roles.Where(role => Enum.IsDefined(role)).Distinct().ToHashSet();
        if (distinctRoles.Count == 0)
        {
            throw new ArgumentException("A user must have at least one known role.", nameof(roles));
        }

        var permissions = distinctRoles
            .SelectMany(RoleCapabilities.For)
            .ToHashSet();
        return new AuthenticatedUser(
            subject.Trim(),
            tenantId.Trim(),
            distinctRoles,
            displayName,
            permissions);
    }
}

public sealed class AuthorizationDeniedException(string message) : Exception(message);

public interface IAuthorizationService
{
    void EnsurePermission(AuthenticatedUser user, Capability permission);

    void EnsureTenant(AuthenticatedUser user, string tenantId);
}

public sealed class RbacAuthorizationService : IAuthorizationService
{
    public void EnsurePermission(AuthenticatedUser user, Capability permission)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.Has(permission))
        {
            throw new AuthorizationDeniedException(
                $"Role set [{string.Join(", ", user.Roles)}] lacks permission {permission}.");
        }
    }

    public void EnsureTenant(AuthenticatedUser user, string tenantId)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (!string.Equals(user.TenantId, tenantId.Trim(), StringComparison.Ordinal))
        {
            throw new AuthorizationDeniedException("Cross-tenant access is denied.");
        }
    }
}

/// <summary>Separation-of-duties checks applied in addition to domain state rules.</summary>
public static class SeparationOfDuties
{
    public static void EnsureRequesterIsNotApprover(string requestedBy, string approverId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(approverId);
        if (string.Equals(requestedBy.Trim(), approverId.Trim(), StringComparison.Ordinal))
        {
            throw new SelfApprovalException(approverId.Trim());
        }
    }
}