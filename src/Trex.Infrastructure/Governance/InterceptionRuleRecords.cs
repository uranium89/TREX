namespace Trex.Infrastructure.Governance;

public sealed class InterceptionRuleRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid? EngagementId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MatcherKind { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public int Priority { get; set; }
    public bool Enabled { get; set; }
}

public sealed class AssetInterceptionRuleRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public string PatternKind { get; set; } = string.Empty;
    public string GateMode { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}