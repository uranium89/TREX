namespace Trex.Infrastructure.Governance;

public sealed class EngagementCredentialRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string Principal { get; set; } = string.Empty;
    public string TargetService { get; set; } = string.Empty;
    public string CredentialKind { get; set; } = string.Empty;
    public string SourceReference { get; set; } = string.Empty;
    public string ProtectedSecret { get; set; } = string.Empty;
    public string MaskedPreview { get; set; } = string.Empty;
    public DateTimeOffset DiscoveredAtUtc { get; set; }
}