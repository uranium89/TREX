namespace Trex.Infrastructure.Engagements;

/// <summary>Optional operator metadata kept beside the immutable engagement aggregate.</summary>
public sealed class EngagementMetadataRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid EngagementId { get; set; }

    public string? Description { get; set; }

    public string? Goal { get; set; }

    public Guid? CategoryId { get; set; }

    public bool IsStarred { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class EngagementCategoryRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ColorHex { get; set; } = "#5b6573";

    public DateTimeOffset CreatedAtUtc { get; set; }
}