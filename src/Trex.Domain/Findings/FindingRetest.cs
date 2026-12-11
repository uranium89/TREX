namespace Trex.Domain.Findings;

public enum FindingRetestResult
{
    StillReproducible,
    Fixed,
    CannotConfirm
}

/// <summary>
/// An append-only retest result. A retest never edits the original finding or its evidence;
/// it records the authorization, method, tool version, and new evidence used.
/// </summary>
public sealed record FindingRetest
{
    private FindingRetest()
    {
    }

    public Guid Id { get; private init; }

    public string TenantId { get; private init; } = string.Empty;

    public Guid FindingId { get; private init; }

    public FindingRetestResult Result { get; private init; }

    public DateTimeOffset RetestedAtUtc { get; private init; }

    public string RoeReference { get; private init; } = string.Empty;

    public string Method { get; private init; } = string.Empty;

    public int ToolVersion { get; private init; }

    public string ActorId { get; private init; } = string.Empty;

    public string? Notes { get; private init; }

    public FindingEvidenceReference? Evidence { get; private init; }

    public static FindingRetest Create(
        Guid id,
        string tenantId,
        Guid findingId,
        FindingRetestResult result,
        DateTimeOffset retestedAtUtc,
        string roeReference,
        string method,
        int toolVersion,
        string actorId,
        string? notes,
        FindingEvidenceReference? evidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roeReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (findingId == Guid.Empty || !Enum.IsDefined(result))
        {
            throw new ArgumentException("A retest requires a finding and a known result.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(toolVersion, 1);
        if (result is FindingRetestResult.StillReproducible or FindingRetestResult.Fixed
            && evidence is null)
        {
            throw new ArgumentException(
                "StillReproducible and Fixed retests require new evidence.",
                nameof(evidence));
        }

        if (result == FindingRetestResult.CannotConfirm
            && string.IsNullOrWhiteSpace(notes))
        {
            throw new ArgumentException(
                "CannotConfirm retests must explain why the outcome is inconclusive.",
                nameof(notes));
        }

        return new FindingRetest
        {
            Id = id,
            TenantId = tenantId.Trim(),
            FindingId = findingId,
            Result = result,
            RetestedAtUtc = retestedAtUtc.ToUniversalTime(),
            RoeReference = roeReference.Trim(),
            Method = method.Trim(),
            ToolVersion = toolVersion,
            ActorId = actorId.Trim(),
            Notes = notes?.Trim(),
            Evidence = evidence
        };
    }

    public static FindingRetest Rehydrate(
        Guid id,
        string tenantId,
        Guid findingId,
        FindingRetestResult result,
        DateTimeOffset retestedAtUtc,
        string roeReference,
        string method,
        int toolVersion,
        string actorId,
        string? notes,
        FindingEvidenceReference? evidence) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            FindingId = findingId,
            Result = result,
            RetestedAtUtc = retestedAtUtc.ToUniversalTime(),
            RoeReference = roeReference,
            Method = method,
            ToolVersion = toolVersion,
            ActorId = actorId,
            Notes = notes,
            Evidence = evidence
        };
}