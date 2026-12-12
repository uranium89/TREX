namespace Trex.Application.Identity;

/// <summary>
/// Operator-console view of the authenticated session. It deliberately exposes only the
/// subject, tenant, role, and capability identifiers already resolved by the API.
/// </summary>
public sealed record CurrentSessionView(
    string Subject,
    string TenantId,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Capabilities);
