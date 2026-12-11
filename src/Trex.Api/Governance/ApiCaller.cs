using Trex.Application.Engagements;
using Trex.Domain.Audit;

namespace Trex.Api.Governance;

/// <summary>
/// Pre-auth request identity. OIDC/RBAC (#37) replaces the header assertion; this keeps the
/// M1 UI and API callable without pretending the header is a production authentication
/// mechanism.
/// </summary>
internal sealed record ApiCaller(string TenantId, ActorContext Actor)
{
    public const string ActorHeader = "X-Actor-Id";
    public const string TenantHeader = "X-Tenant-Id";
    public const string DefaultTenant = "default";
    public const string ItemKey = "trex.governance.caller";

    public static ApiCaller From(HttpContext context)
    {
        if (context.Items.TryGetValue(ItemKey, out var value) && value is ApiCaller caller)
        {
            return caller;
        }

        throw new InvalidOperationException("The governance actor filter did not run.");
    }

    public static ApiCaller? TryRead(HttpContext context)
    {
        var actorId = context.Request.Headers[ActorHeader].ToString().Trim();
        if (string.IsNullOrWhiteSpace(actorId) || actorId.Length > 200)
        {
            return null;
        }

        var tenantId = context.Request.Headers[TenantHeader].ToString().Trim();
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            tenantId = DefaultTenant;
        }

        if (tenantId.Length > 64)
        {
            return null;
        }

        return new ApiCaller(tenantId, new ActorContext(actorId, AuditActorCategory.Human));
    }
}