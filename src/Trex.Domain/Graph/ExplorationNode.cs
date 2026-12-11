namespace Trex.Domain.Graph;

/// <summary>
/// A goal, intent, fact, or finding in the exploration graph. Identity is deterministic from
/// engagement + type + stable key; models cannot choose ids.
/// </summary>
public sealed record ExplorationNode
{
    private ExplorationNode(
        Guid id,
        string tenantId,
        Guid engagementId,
        ExplorationNodeType type,
        string key,
        string label,
        ExplorationCoverage coverage,
        string? provenance,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        Type = type;
        Key = key;
        Label = label;
        Coverage = coverage;
        Provenance = provenance;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public ExplorationNodeType Type { get; }

    public string Key { get; }

    public string Label { get; }

    public ExplorationCoverage Coverage { get; }

    public string? Provenance { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; }

    public static ExplorationNode Create(
        string tenantId,
        Guid engagementId,
        ExplorationNodeType type,
        string key,
        string label,
        ExplorationCoverage coverage,
        string? provenance,
        DateTimeOffset createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(key, nameof(key));
        ArgumentException.ThrowIfNullOrWhiteSpace(label, nameof(label));
        if (key.Trim().Length > 200)
        {
            throw new ArgumentException("Exploration key is too long.", nameof(key));
        }

        if (label.Trim().Length > 500)
        {
            throw new ArgumentException("Exploration label is too long.", nameof(label));
        }

        if (!Enum.IsDefined(type) || !Enum.IsDefined(coverage))
        {
            throw new ArgumentException("Unknown exploration type or coverage.");
        }

        if (provenance is not null && provenance.Trim().Length > 1000)
        {
            throw new ArgumentException("provenance is too long.", nameof(provenance));
        }

        var id = GraphIdentity.Create(
            tenantId, engagementId.ToString("D"), "exploration-node", type.ToString(), key.Trim());
        var now = createdAtUtc.ToUniversalTime();

        return new ExplorationNode(
            id,
            tenantId.Trim(),
            engagementId,
            type,
            key.Trim(),
            label.Trim(),
            coverage,
            string.IsNullOrWhiteSpace(provenance) ? null : provenance.Trim(),
            now,
            now);
    }

    public static ExplorationNode Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        ExplorationNodeType type,
        string key,
        string label,
        ExplorationCoverage coverage,
        string? provenance,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc) =>
        new(
            id,
            tenantId,
            engagementId,
            type,
            key,
            label,
            coverage,
            provenance,
            createdAtUtc.ToUniversalTime(),
            updatedAtUtc.ToUniversalTime());

    public ExplorationNode Merge(
        ExplorationCoverage coverage,
        string? provenance,
        DateTimeOffset updatedAtUtc) =>
        new(
            Id,
            TenantId,
            EngagementId,
            Type,
            Key,
            Label,
            MergeCoverage(Coverage, coverage),
            string.IsNullOrWhiteSpace(provenance) ? Provenance : provenance.Trim(),
            CreatedAtUtc,
            updatedAtUtc.ToUniversalTime());

    public static ExplorationCoverage MergeCoverage(
        ExplorationCoverage current,
        ExplorationCoverage observed)
    {
        if (current == ExplorationCoverage.Denied || observed == ExplorationCoverage.Denied)
        {
            return ExplorationCoverage.Denied;
        }

        if (current == ExplorationCoverage.Unknown || observed == ExplorationCoverage.Unknown)
        {
            return ExplorationCoverage.Unknown;
        }

        if (current == ExplorationCoverage.Unexplored)
        {
            return observed;
        }

        if (observed == ExplorationCoverage.Unexplored)
        {
            return current;
        }

        if (current == ExplorationCoverage.InProgress || observed == ExplorationCoverage.InProgress)
        {
            return ExplorationCoverage.InProgress;
        }

        if (current == ExplorationCoverage.Explored && observed == ExplorationCoverage.Explored)
        {
            return ExplorationCoverage.Explored;
        }

        return ExplorationCoverage.Unexplored;
    }
}