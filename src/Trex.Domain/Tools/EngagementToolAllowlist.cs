namespace Trex.Domain.Tools;

/// <summary>Human-approved tool version allowlisted for one engagement.</summary>
public sealed record EngagementToolAllowlist
{
    private EngagementToolAllowlist(
        string tenantId,
        Guid engagementId,
        Guid toolId,
        int toolVersion,
        bool isEnabled,
        long revision,
        string approvedBy,
        DateTimeOffset approvedAtUtc)
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        ToolId = toolId;
        ToolVersion = toolVersion;
        IsEnabled = isEnabled;
        Revision = revision;
        ApprovedBy = approvedBy;
        ApprovedAtUtc = approvedAtUtc;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid ToolId { get; }

    public int ToolVersion { get; }

    public bool IsEnabled { get; private set; }

    public long Revision { get; private set; }

    public string ApprovedBy { get; }

    public DateTimeOffset ApprovedAtUtc { get; }

    public static EngagementToolAllowlist Create(
        string tenantId,
        Guid engagementId,
        Guid toolId,
        int toolVersion,
        bool isEnabled,
        string approvedBy,
        DateTimeOffset approvedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedBy, nameof(approvedBy));
        if (engagementId == Guid.Empty || toolId == Guid.Empty)
        {
            throw new ArgumentException("Allowlist entries require engagement and tool ids.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(toolVersion, 1);

        return new EngagementToolAllowlist(
            tenantId.Trim(),
            engagementId,
            toolId,
            toolVersion,
            isEnabled,
            0,
            approvedBy.Trim(),
            approvedAtUtc.ToUniversalTime());
    }

    public static EngagementToolAllowlist Rehydrate(
        string tenantId,
        Guid engagementId,
        Guid toolId,
        int toolVersion,
        bool isEnabled,
        long revision,
        string approvedBy,
        DateTimeOffset approvedAtUtc) =>
        new(tenantId, engagementId, toolId, toolVersion, isEnabled, revision, approvedBy, approvedAtUtc.ToUniversalTime());

    public EngagementToolAllowlist SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        Revision++;
        return this;
    }
}