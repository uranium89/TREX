using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Scope;

namespace Trex.Domain.Governance;

/// <summary>
/// One immutable version of the signed authorization that bounds an engagement. Draft
/// versions can be approved; approved content cannot be edited. Changes require a new draft
/// version that is reviewed and approved separately.
/// </summary>
public sealed class RulesOfEngagement : IEngagementAuthorization
{
    private const int MaxTenantIdLength = 64;
    private const int MaxAuthorizingPartyLength = 300;
    private const int MaxSignatureMetadataLength = 2000;
    private const int MaxTimeZoneIdLength = 100;
    private const int MaxActorIdLength = 200;
    private const int MaxCorrelationIdLength = 200;
    private readonly IReadOnlyList<ScopeRule> _allowRules;
    private readonly IReadOnlyList<ScopeRule> _denyRules;
    private readonly IReadOnlyList<ActionClass> _permittedActionClasses;
    private readonly IReadOnlyList<RateLimit> _rateLimits;

    private RulesOfEngagement(
        string tenantId,
        Guid id,
        Guid engagementId,
        int version,
        int? amendsVersion,
        RoeStatus status,
        string authorizingParty,
        string documentHash,
        string signatureMetadata,
        DateTimeOffset validFromUtc,
        DateTimeOffset validUntilUtc,
        string timeZoneId,
        IReadOnlyList<ScopeRule> allowRules,
        IReadOnlyList<ScopeRule> denyRules,
        IReadOnlyList<ActionClass> permittedActionClasses,
        IReadOnlyList<RateLimit> rateLimits,
        string createdBy,
        DateTimeOffset createdAtUtc,
        string? approvedBy,
        DateTimeOffset? approvedAtUtc,
        string? approvalCorrelationId,
        long revision)
    {
        TenantId = tenantId;
        Id = id;
        EngagementId = engagementId;
        Version = version;
        AmendsVersion = amendsVersion;
        Status = status;
        AuthorizingParty = authorizingParty;
        DocumentHash = documentHash;
        SignatureMetadata = signatureMetadata;
        ValidFromUtc = validFromUtc;
        ValidUntilUtc = validUntilUtc;
        TimeZoneId = timeZoneId;
        _allowRules = allowRules;
        _denyRules = denyRules;
        _permittedActionClasses = permittedActionClasses;
        _rateLimits = rateLimits;
        CreatedBy = createdBy;
        CreatedAtUtc = createdAtUtc;
        ApprovedBy = approvedBy;
        ApprovedAtUtc = approvedAtUtc;
        ApprovalCorrelationId = approvalCorrelationId;
        Revision = revision;
    }

    public string TenantId { get; }

    public Guid Id { get; }

    public Guid EngagementId { get; }

    public int Version { get; }

    public int? AmendsVersion { get; }

    public RoeStatus Status { get; private set; }

    public string AuthorizingParty { get; }

    public string DocumentHash { get; }

    public string SignatureMetadata { get; }

    public DateTimeOffset ValidFromUtc { get; }

    public DateTimeOffset ValidUntilUtc { get; }

    public string TimeZoneId { get; }

    public IReadOnlyList<ScopeRule> AllowRules => _allowRules;

    public IReadOnlyList<ScopeRule> DenyRules => _denyRules;

    public IReadOnlyList<ActionClass> PermittedActionClasses => _permittedActionClasses;

    public IReadOnlyList<RateLimit> RateLimits => _rateLimits;

    public string CreatedBy { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAtUtc { get; private set; }

    public string? ApprovalCorrelationId { get; private set; }

    /// <summary>Optimistic concurrency token for approval/supersession metadata changes.</summary>
    public long Revision { get; private set; }

    public string AuthorizationReference => $"{Id:D}:v{Version}";

    public static RulesOfEngagement CreateDraft(
        string tenantId,
        Guid engagementId,
        int version,
        int? amendsVersion,
        string authorizingParty,
        string documentHash,
        string signatureMetadata,
        DateTimeOffset validFromUtc,
        DateTimeOffset validUntilUtc,
        string timeZoneId,
        IEnumerable<ScopeRule> allowRules,
        IEnumerable<ScopeRule> denyRules,
        IEnumerable<ActionClass> permittedActionClasses,
        IEnumerable<RateLimit> rateLimits,
        string actorId,
        DateTimeOffset createdAtUtc,
        Guid? id = null)
    {
        ValidateRequired(tenantId, nameof(tenantId), MaxTenantIdLength);
        ValidateRequired(authorizingParty, nameof(authorizingParty), MaxAuthorizingPartyLength);
        ValidateRequired(signatureMetadata, nameof(signatureMetadata), MaxSignatureMetadataLength);
        ValidateRequired(timeZoneId, nameof(timeZoneId), MaxTimeZoneIdLength);
        ValidateRequired(actorId, nameof(actorId), MaxActorIdLength);
        ValidateDocumentHash(documentHash);
        ValidateTimeZone(timeZoneId);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);

        if (amendsVersion is not null && amendsVersion >= version)
        {
            throw new ArgumentException("An amendment must reference an earlier version.", nameof(amendsVersion));
        }

        var from = validFromUtc.ToUniversalTime();
        var until = validUntilUtc.ToUniversalTime();
        if (until <= from)
        {
            throw new ArgumentException("The RoE validity window must end after it starts.", nameof(validUntilUtc));
        }

        var allow = ValidateRules(allowRules, ScopeListKind.Allow);
        var deny = ValidateRules(denyRules, ScopeListKind.Deny);
        ValidateNoContradiction(allow, deny);

        var actions = ValidateActionClasses(permittedActionClasses);
        var limits = ValidateRateLimits(rateLimits);

        return new RulesOfEngagement(
            tenantId.Trim(),
            id ?? Guid.NewGuid(),
            engagementId,
            version,
            amendsVersion,
            RoeStatus.Draft,
            authorizingParty.Trim(),
            documentHash.Trim().ToLowerInvariant(),
            signatureMetadata.Trim(),
            from,
            until,
            timeZoneId.Trim(),
            allow,
            deny,
            actions,
            limits,
            actorId.Trim(),
            createdAtUtc.ToUniversalTime(),
            null,
            null,
            null,
            0);
    }

    /// <summary>Persistence rehydration. Does not revalidate stored content.</summary>
    public static RulesOfEngagement Rehydrate(
        string tenantId,
        Guid id,
        Guid engagementId,
        int version,
        int? amendsVersion,
        RoeStatus status,
        string authorizingParty,
        string documentHash,
        string signatureMetadata,
        DateTimeOffset validFromUtc,
        DateTimeOffset validUntilUtc,
        string timeZoneId,
        IReadOnlyList<ScopeRule> allowRules,
        IReadOnlyList<ScopeRule> denyRules,
        IReadOnlyList<ActionClass> permittedActionClasses,
        IReadOnlyList<RateLimit> rateLimits,
        string createdBy,
        DateTimeOffset createdAtUtc,
        string? approvedBy,
        DateTimeOffset? approvedAtUtc,
        string? approvalCorrelationId,
        long revision) =>
        new(
            tenantId,
            id,
            engagementId,
            version,
            amendsVersion,
            status,
            authorizingParty,
            documentHash,
            signatureMetadata,
            validFromUtc.ToUniversalTime(),
            validUntilUtc.ToUniversalTime(),
            timeZoneId,
            allowRules,
            denyRules,
            permittedActionClasses,
            rateLimits,
            createdBy,
            createdAtUtc.ToUniversalTime(),
            approvedBy,
            approvedAtUtc?.ToUniversalTime(),
            approvalCorrelationId,
            revision);

    public void Approve(
        string actorId,
        AuditActorCategory actorCategory,
        DateTimeOffset approvedAtUtc,
        string correlationId)
    {
        if (Status != RoeStatus.Draft)
        {
            throw new InvalidRoeStateException(Status, "approve");
        }

        ValidateRequired(actorId, nameof(actorId), MaxActorIdLength);
        ValidateRequired(correlationId, nameof(correlationId), MaxCorrelationIdLength);
        _ = actorCategory;

        if (string.Equals(actorId.Trim(), CreatedBy, StringComparison.Ordinal))
        {
            throw new SelfApprovalException(actorId.Trim());
        }

        var approvedAt = approvedAtUtc.ToUniversalTime();
        if (approvedAt >= ValidUntilUtc)
        {
            throw new ArgumentException(
                "An expired Rules of Engagement version cannot be approved.",
                nameof(approvedAtUtc));
        }

        Status = RoeStatus.Approved;
        ApprovedBy = actorId.Trim();
        ApprovedAtUtc = approvedAt;
        ApprovalCorrelationId = correlationId.Trim();
        Revision++;
    }

    public void Supersede()
    {
        if (Status != RoeStatus.Approved)
        {
            throw new InvalidRoeStateException(Status, "supersede");
        }

        Status = RoeStatus.Superseded;
        Revision++;
    }

    public bool IsValidAt(DateTimeOffset instant) =>
        Status == RoeStatus.Approved
        && instant.ToUniversalTime() >= ValidFromUtc
        && instant.ToUniversalTime() <= ValidUntilUtc;

    private static List<ScopeRule> ValidateRules(
        IEnumerable<ScopeRule> rules,
        ScopeListKind expectedKind)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var result = new List<ScopeRule>();
        var signatures = new HashSet<(ScopeTargetType, string, PortRange?)>();

        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (rule.ListKind != expectedKind)
            {
                throw new ArgumentException(
                    $"A {expectedKind} scope list cannot contain a {rule.ListKind} rule.",
                    nameof(rules));
            }

            if (!signatures.Add((rule.TargetType, rule.Pattern, rule.Ports)))
            {
                throw new ArgumentException(
                    $"Duplicate scope rule '{rule.Pattern}'.",
                    nameof(rules));
            }

            result.Add(rule);
        }

        return result;
    }

    private static void ValidateNoContradiction(
        IReadOnlyList<ScopeRule> allow,
        IReadOnlyList<ScopeRule> deny)
    {
        var denied = deny
            .Select(rule => (rule.TargetType, rule.Pattern, rule.Ports))
            .ToHashSet();

        foreach (var rule in allow)
        {
            if (denied.Contains((rule.TargetType, rule.Pattern, rule.Ports)))
            {
                throw new ArgumentException(
                    $"Scope rule '{rule.Pattern}' appears in both allowlist and denylist.",
                    nameof(allow));
            }
        }
    }

    private static ActionClass[] ValidateActionClasses(
        IEnumerable<ActionClass> actionClasses)
    {
        ArgumentNullException.ThrowIfNull(actionClasses);

        var result = actionClasses.Distinct().Order().ToArray();
        if (result.Length == 0)
        {
            throw new ArgumentException(
                "An RoE must permit at least one action class.",
                nameof(actionClasses));
        }

        if (result.Any(action => !Enum.IsDefined(action)))
        {
            throw new ArgumentException("Unknown action class.", nameof(actionClasses));
        }

        return result;
    }

    private static RateLimit[] ValidateRateLimits(IEnumerable<RateLimit> rateLimits)
    {
        ArgumentNullException.ThrowIfNull(rateLimits);

        var result = rateLimits.ToArray();
        if (result.Length == 0)
        {
            throw new ArgumentException(
                "An RoE must define at least one rate limit.",
                nameof(rateLimits));
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var limit in result)
        {
            ArgumentNullException.ThrowIfNull(limit);
            if (!names.Add(limit.Name))
            {
                throw new ArgumentException(
                    $"Duplicate rate limit name '{limit.Name}'.",
                    nameof(rateLimits));
            }
        }

        return result;
    }

    private static void ValidateDocumentHash(string documentHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentHash, nameof(documentHash));
        var hash = documentHash.Trim();
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException(
                "documentHash must be a 64-character SHA-256 hex digest.",
                nameof(documentHash));
        }
    }

    private static void ValidateTimeZone(string timeZoneId)
    {
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new ArgumentException(
                $"Unknown time zone '{timeZoneId}'.",
                nameof(timeZoneId),
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new ArgumentException(
                $"Invalid time zone '{timeZoneId}'.",
                nameof(timeZoneId),
                exception);
        }
    }

    private static void ValidateRequired(string? value, string parameterName, int maxLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (value.Trim().Length > maxLength)
        {
            throw new ArgumentException(
                $"{parameterName} must be at most {maxLength} characters.",
                parameterName);
        }
    }
}