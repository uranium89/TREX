using Trex.Domain.Engagements;

namespace Trex.Infrastructure.Engagements;

/// <summary>EF Core persistence shape for the engagement aggregate.</summary>
public sealed class EngagementRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public EngagementState State { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public long Version { get; set; }

    public Guid? TemplateId { get; set; }

    public int? TemplateVersion { get; set; }

    public static EngagementRecord FromDomain(Engagement engagement) => new()
    {
        TenantId = engagement.TenantId,
        Id = engagement.Id,
        Name = engagement.Name,
        State = engagement.State,
        CreatedAtUtc = engagement.CreatedAtUtc,
        UpdatedAtUtc = engagement.UpdatedAtUtc,
        CreatedBy = engagement.CreatedBy,
        Version = engagement.Version,
        TemplateId = engagement.TemplateId,
        TemplateVersion = engagement.TemplateVersion
    };

    public Engagement ToDomain() => Engagement.Rehydrate(
        TenantId,
        Id,
        Name,
        State,
        CreatedAtUtc,
        UpdatedAtUtc,
        CreatedBy,
        Version,
        TemplateId,
        TemplateVersion);
}