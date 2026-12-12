namespace Trex.Infrastructure.Persistence;

/// <summary>
/// Minimal persistence probe used by the foundation migration. It is deliberately not a
/// product entity: governance aggregates arrive with the M1 domain model.
/// </summary>
public sealed class SystemSetting
{
    private SystemSetting()
    {
    }

    public SystemSetting(string tenantId, string key, string value, DateTimeOffset updatedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        TenantId = tenantId;
        Key = key;
        Value = value;
        UpdatedAtUtc = updatedAtUtc;
    }

    /// <summary>
    /// Reserved isolation key. Tenant enforcement is NOT implemented in the M0 baseline;
    /// cross-tenant filtering and authorization are delivered by issue #38.
    /// </summary>
    public string TenantId { get; private set; } = string.Empty;

    public string Key { get; private set; } = string.Empty;

    public string Value { get; private set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public void Update(string value, DateTimeOffset updatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
        UpdatedAtUtc = updatedAtUtc;
    }
}