namespace Trex.Application.Identity;

/// <summary>
/// Ambient tenant for the current request/job. Contexts are set by trusted authentication or
/// job dispatch code, never by model output or a request body. Query filters use the same
/// static async-local value so EF and raw application checks agree.
/// </summary>
public static class TenantFilterState
{
    private static readonly AsyncLocal<string?> Current = new();

    public static string? TenantId
    {
        get => Current.Value;
        set => Current.Value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

public interface ITenantContext
{
    string? TenantId { get; }

    bool IsSet { get; }

    void SetTenant(string tenantId);

    void Clear();
}

public sealed class TenantContext : ITenantContext
{
    public string? TenantId => TenantFilterState.TenantId;

    public bool IsSet => !string.IsNullOrWhiteSpace(TenantId);

    public void SetTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (tenantId.Trim().Length > 64)
        {
            throw new ArgumentException("Tenant id is too long.", nameof(tenantId));
        }

        TenantFilterState.TenantId = tenantId;
    }

    public void Clear() => TenantFilterState.TenantId = null;
}

public sealed class TenantIsolationException(string message) : Exception(message);

public static class TenantGuard
{
    /// <summary>
    /// Fails closed when a tenant context is registered but unset, and denies a mismatch.
    /// A null context is only for system/test composition without tenant scoping.
    /// </summary>
    public static void Ensure(ITenantContext? context, string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (context is null)
        {
            return;
        }

        if (!context.IsSet)
        {
            throw new TenantIsolationException(
                "Tenant context is required for this operation.");
        }

        if (!string.Equals(context.TenantId, tenantId.Trim(), StringComparison.Ordinal))
        {
            throw new TenantIsolationException("Cross-tenant access is denied.");
        }
    }
}