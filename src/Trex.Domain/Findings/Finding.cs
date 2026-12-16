using System.Text.RegularExpressions;

using Trex.Domain.Evidence;

namespace Trex.Domain.Findings;

public enum FindingStatus
{
    Proposed,
    Verified,
    Rejected
}

public enum FindingSourceKind
{
    AgentProposal,
    ToolObservation,
    Human
}

public enum FindingSeveritySource
{
    AgentProposed,
    HumanReviewed
}

public enum FindingTransitionKind
{
    Created,
    SeverityReviewed,
    Verified,
    Retest
}

/// <summary>One captured evidence item and the exact quote that supports a finding.</summary>
public sealed partial record FindingEvidenceReference
{
    private FindingEvidenceReference(
        Guid evidenceId,
        EvidenceDirection direction,
        string sha256,
        string quote)
    {
        EvidenceId = evidenceId;
        Direction = direction;
        Sha256 = sha256;
        Quote = quote;
    }

    public Guid EvidenceId { get; }

    public EvidenceDirection Direction { get; }

    public string Sha256 { get; }

    public string Quote { get; }

    public static FindingEvidenceReference Create(
        Guid evidenceId,
        EvidenceDirection direction,
        string sha256,
        string quote)
    {
        if (evidenceId == Guid.Empty)
        {
            throw new ArgumentException("Evidence id is required.", nameof(evidenceId));
        }

        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentException("Unknown evidence direction.", nameof(direction));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sha256, nameof(sha256));
        var digest = sha256.Trim().ToLowerInvariant();
        if (digest.Length != 64 || !digest.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("Evidence digest must be SHA-256 hex.", nameof(sha256));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(quote, nameof(quote));
        var trimmed = quote.Trim();
        if (trimmed.Length is < MinimumQuoteLength or > 2000)
        {
            throw new ArgumentException(
                $"A verification quote must be between {MinimumQuoteLength} and 2000 characters.",
                nameof(quote));
        }

        if (trimmed.Contains("[REDACTED]", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("[TRUNCATED]", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "A verification quote cannot contain redaction or truncation markers.",
                nameof(quote));
        }

        return new FindingEvidenceReference(evidenceId, direction, digest, trimmed);
    }

    /// <summary>Shortest quote accepted as meaningful verification evidence.</summary>
    public const int MinimumQuoteLength = 12;
}

/// <summary>
/// Proof produced by the service after reading stored evidence and matching the exact quote
/// against the decrypted, integrity-checked content. The domain still validates shape.
/// </summary>
public sealed record FindingEvidenceProof(
    Guid EvidenceId,
    EvidenceDirection Direction,
    string Sha256,
    string Quote,
    DateTimeOffset MatchedAtUtc)
{
    public FindingEvidenceReference ToReference() =>
        FindingEvidenceReference.Create(EvidenceId, Direction, Sha256, Quote);
}

/// <summary>
/// A proposed or verified finding. The original summary is immutable; verification appends
/// an evidence reference and transition metadata instead of rewriting the claim.
/// </summary>
public sealed partial class Finding
{
    private readonly List<FindingEvidenceReference> _evidence;

    private Finding(
        Guid id,
        string tenantId,
        Guid engagementId,
        string title,
        string summary,
        FindingStatus status,
        string cvssV4Vector,
        decimal cvssScore,
        FindingSeveritySource severitySource,
        string? severityReviewedBy,
        string? cweId,
        string affectedHost,
        int affectedPort,
        FindingSourceKind sourceKind,
        string sourceReference,
        string originalClaim,
        string createdBy,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? verifiedBy,
        DateTimeOffset? verifiedAtUtc,
        IReadOnlyList<FindingEvidenceReference> evidence,
        long revision)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        Title = title;
        Summary = summary;
        Status = status;
        CvssV4Vector = cvssV4Vector;
        CvssScore = cvssScore;
        SeveritySource = severitySource;
        SeverityReviewedBy = severityReviewedBy;
        CweId = cweId;
        AffectedHost = affectedHost;
        AffectedPort = affectedPort;
        SourceKind = sourceKind;
        SourceReference = sourceReference;
        OriginalClaim = originalClaim;
        CreatedBy = createdBy;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        VerifiedBy = verifiedBy;
        VerifiedAtUtc = verifiedAtUtc;
        _evidence = [.. evidence];
        Revision = revision;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public string Title { get; }

    public string Summary { get; }

    public FindingStatus Status { get; private set; }

    public string CvssV4Vector { get; private set; }

    public decimal CvssScore { get; private set; }

    public FindingSeveritySource SeveritySource { get; private set; }

    public string? SeverityReviewedBy { get; private set; }

    public string? CweId { get; }

    public string AffectedHost { get; }

    public int AffectedPort { get; }

    public FindingSourceKind SourceKind { get; }

    public string SourceReference { get; }

    /// <summary>The first recorded claim; never rewritten by verification.</summary>
    public string OriginalClaim { get; }

    public string CreatedBy { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public string? VerifiedBy { get; private set; }

    public DateTimeOffset? VerifiedAtUtc { get; private set; }

    public IReadOnlyList<FindingEvidenceReference> Evidence => _evidence;

    public long Revision { get; private set; }

    public static Finding Create(
        Guid id,
        string tenantId,
        Guid engagementId,
        string title,
        string summary,
        string cvssV4Vector,
        decimal cvssScore,
        string? cweId,
        string affectedHost,
        int affectedPort,
        FindingSourceKind sourceKind,
        string sourceReference,
        string createdBy,
        DateTimeOffset createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(title, nameof(title));
        ArgumentException.ThrowIfNullOrWhiteSpace(summary, nameof(summary));
        ArgumentException.ThrowIfNullOrWhiteSpace(affectedHost, nameof(affectedHost));
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceReference, nameof(sourceReference));
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy, nameof(createdBy));
        if (engagementId == Guid.Empty)
        {
            throw new ArgumentException("A finding requires an engagement id.", nameof(engagementId));
        }

        if (!Enum.IsDefined(sourceKind))
        {
            throw new ArgumentException("Unknown finding source.", nameof(sourceKind));
        }

        var trimmedTitle = SingleLine(title);
        if (trimmedTitle.Length == 0)
        {
            throw new ArgumentException("Finding title is empty after removing control characters.", nameof(title));
        }

        var trimmedSummary = summary.Trim();
        if (trimmedTitle.Length > 300)
        {
            throw new ArgumentException("Finding title is too long.", nameof(title));
        }

        if (trimmedSummary.Length > 8000)
        {
            throw new ArgumentException("Finding summary is too long.", nameof(summary));
        }

        var host = affectedHost.Trim();
        if (host.Length > 253 || Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new ArgumentException(
                "Affected host must be a host name or IP address.", nameof(affectedHost));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(affectedPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(affectedPort, 65535);
        var vector = ValidateCvssVector(cvssV4Vector);
        ValidateScore(cvssScore);
        var cwe = ValidateCwe(cweId);

        return new Finding(
            id,
            tenantId.Trim(),
            engagementId,
            trimmedTitle,
            trimmedSummary,
            FindingStatus.Proposed,
            vector,
            cvssScore,
            FindingSeveritySource.AgentProposed,
            null,
            cwe,
            host,
            affectedPort,
            sourceKind,
            sourceReference.Trim(),
            trimmedSummary,
            createdBy.Trim(),
            createdAtUtc.ToUniversalTime(),
            createdAtUtc.ToUniversalTime(),
            null,
            null,
            [],
            0);
    }

    /// <summary>Records a human severity decision required before verification.</summary>
    public void ReviewSeverity(
        string cvssV4Vector,
        decimal cvssScore,
        string reviewer,
        DateTimeOffset reviewedAtUtc)
    {
        if (Status != FindingStatus.Proposed)
        {
            throw new FindingVerificationException(
                "Severity can only be reviewed while the finding is proposed.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reviewer, nameof(reviewer));
        if (string.Equals(reviewer.Trim(), CreatedBy, StringComparison.Ordinal))
        {
            throw new Trex.Domain.Governance.SelfApprovalException(reviewer.Trim());
        }

        CvssV4Vector = ValidateCvssVector(cvssV4Vector);
        ValidateScore(cvssScore);
        CvssScore = cvssScore;
        SeveritySource = FindingSeveritySource.HumanReviewed;
        SeverityReviewedBy = reviewer.Trim();
        UpdatedAtUtc = reviewedAtUtc.ToUniversalTime();
        Revision++;
    }

    /// <summary>
    /// Transitions to Verified. Callers must have read integrity-checked content and matched
    /// the exact quote; the proof shape is validated again here.
    /// </summary>
    public void Verify(
        FindingEvidenceProof proof,
        string verifiedBy,
        DateTimeOffset verifiedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedBy, nameof(verifiedBy));

        if (Status != FindingStatus.Proposed)
        {
            throw new FindingVerificationException(
                $"Only a proposed finding can be verified; current status is {Status}.");
        }

        if (SeveritySource != FindingSeveritySource.HumanReviewed
            || string.IsNullOrWhiteSpace(SeverityReviewedBy))
        {
            throw new FindingVerificationException(
                "Severity must be reviewed by a human before the finding can be verified.");
        }

        if (proof.MatchedAtUtc > verifiedAtUtc.ToUniversalTime().AddMinutes(1))
        {
            throw new FindingVerificationException(
                "Evidence proof is from the future and cannot be trusted.");
        }

        var reference = proof.ToReference();
        if (_evidence.Any(item =>
            item.EvidenceId == reference.EvidenceId && item.Direction == reference.Direction))
        {
            throw new FindingVerificationException("That evidence item is already attached.");
        }

        _evidence.Add(reference);
        Status = FindingStatus.Verified;
        VerifiedBy = verifiedBy.Trim();
        VerifiedAtUtc = verifiedAtUtc.ToUniversalTime();
        UpdatedAtUtc = verifiedAtUtc.ToUniversalTime();
        Revision++;
    }

    public FindingTransition Transition(
        FindingTransitionKind kind,
        FindingStatus from,
        string actorId,
        DateTimeOffset atUtc,
        string? reason = null,
        string? evidenceReference = null,
        string? detail = null) =>
        FindingTransition.Create(
            Guid.NewGuid(),
            TenantId,
            Id,
            kind,
            from,
            Status,
            actorId,
            atUtc,
            reason,
            evidenceReference,
            detail);

    public static Finding Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        string title,
        string summary,
        FindingStatus status,
        string cvssV4Vector,
        decimal cvssScore,
        FindingSeveritySource severitySource,
        string? severityReviewedBy,
        string? cweId,
        string affectedHost,
        int affectedPort,
        FindingSourceKind sourceKind,
        string sourceReference,
        string originalClaim,
        string createdBy,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? verifiedBy,
        DateTimeOffset? verifiedAtUtc,
        IReadOnlyList<FindingEvidenceReference> evidence,
        long revision) =>
        new(
            id,
            tenantId,
            engagementId,
            title,
            summary,
            status,
            cvssV4Vector,
            cvssScore,
            severitySource,
            severityReviewedBy,
            cweId,
            affectedHost,
            affectedPort,
            sourceKind,
            sourceReference,
            originalClaim,
            createdBy,
            createdAtUtc.ToUniversalTime(),
            updatedAtUtc.ToUniversalTime(),
            verifiedBy,
            verifiedAtUtc?.ToUniversalTime(),
            evidence,
            revision);

    /// <summary>Normalizes a free-text field to one line without control characters.</summary>
    private static string SingleLine(string value) =>
        new string(value
            .Trim()
            .Select(character => character is '\r' or '\n' ? ' ' : character)
            .Where(character => !char.IsControl(character))
            .ToArray()).Trim();

    private static string ValidateCvssVector(string vector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vector, nameof(vector));
        var trimmed = vector.Trim();
        if (!trimmed.StartsWith("CVSS:4.0/", StringComparison.Ordinal))
        {
            throw new ArgumentException("CVSS vector must start with CVSS:4.0/.", nameof(vector));
        }

        var metrics = new Dictionary<string, string>(StringComparer.Ordinal);
        var parts = trimmed["CVSS:4.0/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new ArgumentException("CVSS vector has no metrics.", nameof(vector));
        }

        foreach (var part in parts)
        {
            var separator = part.IndexOf(':', StringComparison.Ordinal);
            if (separator <= 0 || separator == part.Length - 1)
            {
                throw new ArgumentException("CVSS vector contains a malformed metric.", nameof(vector));
            }

            var name = part[..separator];
            var value = part[(separator + 1)..];
            if (!CvssMetricPattern().IsMatch(name)
                || value.Length != 1
                || !char.IsAsciiLetterUpper(value[0]))
            {
                throw new ArgumentException(
                    $"CVSS metric '{name}' is not a recognized v4 metric.",
                    nameof(vector));
            }

            if (!metrics.TryAdd(name, value))
            {
                throw new ArgumentException($"CVSS metric '{name}' is duplicated.", nameof(vector));
            }
        }

        foreach (var required in RequiredMetrics)
        {
            if (!metrics.ContainsKey(required))
            {
                throw new ArgumentException(
                    $"CVSS v4 vector is missing required metric '{required}'.",
                    nameof(vector));
            }
        }

        return trimmed;
    }

    private static void ValidateScore(decimal score)
    {
        if (score is < 0m or > 10m)
        {
            throw new ArgumentOutOfRangeException(nameof(score), "CVSS score must be 0.0-10.0.");
        }

        var rounded = decimal.Round(score, 1);
        if (rounded != score)
        {
            throw new ArgumentException("CVSS score must have at most one decimal place.", nameof(score));
        }
    }

    private static string? ValidateCwe(string? cweId)
    {
        if (string.IsNullOrWhiteSpace(cweId))
        {
            return null;
        }

        var trimmed = cweId.Trim().ToUpperInvariant();
        if (!CwePattern().IsMatch(trimmed))
        {
            throw new ArgumentException("CWE must be formatted as CWE-<number>.", nameof(cweId));
        }

        return trimmed;
    }

    private static readonly string[] RequiredMetrics =
    [
        "AV", "AC", "AT", "PR", "UI", "VC", "VI", "VA", "SC", "SI", "SA"
    ];

    [GeneratedRegex("^(AV|AC|AT|PR|UI|VC|VI|VA|SC|SI|SA|E|CR|IR|AR|MAV|MAC|MAT|MPR|MUI|MVC|MVI|MVA|MSC|MSI|MSA|S|AU|R|V|RE|U)$", RegexOptions.CultureInvariant)]
    private static partial Regex CvssMetricPattern();

    [GeneratedRegex("^CWE-[1-9][0-9]{0,5}$", RegexOptions.CultureInvariant)]
    private static partial Regex CwePattern();
}

public sealed class FindingVerificationException(string message)
    : Exception(message);

/// <summary>Append-only record of a finding state or severity change.</summary>
public sealed record FindingTransition
{
    private FindingTransition()
    {
    }

    public Guid Id { get; private init; }

    public string TenantId { get; private init; } = string.Empty;

    public Guid FindingId { get; private init; }

    public FindingTransitionKind Kind { get; private init; }

    public FindingStatus FromStatus { get; private init; }

    public FindingStatus ToStatus { get; private init; }

    public string ActorId { get; private init; } = string.Empty;

    public DateTimeOffset OccurredAtUtc { get; private init; }

    public string? Reason { get; private init; }

    public string? EvidenceReference { get; private init; }

    public string? Detail { get; private init; }

    public static FindingTransition Create(
        Guid id,
        string tenantId,
        Guid findingId,
        FindingTransitionKind kind,
        FindingStatus fromStatus,
        FindingStatus toStatus,
        string actorId,
        DateTimeOffset occurredAtUtc,
        string? reason,
        string? evidenceReference,
        string? detail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (findingId == Guid.Empty || !Enum.IsDefined(kind))
        {
            throw new ArgumentException("A transition requires a finding and kind.");
        }

        return new FindingTransition
        {
            Id = id,
            TenantId = tenantId.Trim(),
            FindingId = findingId,
            Kind = kind,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            ActorId = actorId.Trim(),
            OccurredAtUtc = occurredAtUtc.ToUniversalTime(),
            Reason = reason,
            EvidenceReference = evidenceReference,
            Detail = detail
        };
    }

    public static FindingTransition Rehydrate(
        Guid id,
        string tenantId,
        Guid findingId,
        FindingTransitionKind kind,
        FindingStatus fromStatus,
        FindingStatus toStatus,
        string actorId,
        DateTimeOffset occurredAtUtc,
        string? reason,
        string? evidenceReference,
        string? detail) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            FindingId = findingId,
            Kind = kind,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            ActorId = actorId,
            OccurredAtUtc = occurredAtUtc.ToUniversalTime(),
            Reason = reason,
            EvidenceReference = evidenceReference,
            Detail = detail
        };
}