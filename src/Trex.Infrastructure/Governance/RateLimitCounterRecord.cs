namespace Trex.Infrastructure.Governance;

public sealed class RateLimitCounterRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string Bucket { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset WindowStartUtc { get; set; }
    public long Count { get; set; }
}