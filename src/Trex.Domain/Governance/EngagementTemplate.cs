using System.Text.RegularExpressions;

namespace Trex.Domain.Governance;

/// <summary>
/// Reusable, non-authorizing engagement configuration. Templates intentionally have no
/// fields for signed RoE documents, approvals, credentials, or an approved state; starting
/// from a template always creates a Draft that still needs a newly authored and approved RoE.
/// </summary>
public sealed partial class EngagementTemplate
{
    private const int MaxTenantIdLength = 64;
    private const int MaxNameLength = 200;
    private const int MaxActorIdLength = 200;
    private readonly IReadOnlyDictionary<ActionClass, ApprovalMode> _actionPolicyDefaults;
    private readonly IReadOnlyList<RateLimit> _rateLimits;
    private readonly IReadOnlyList<string> _toolProfiles;

    private EngagementTemplate(
        string tenantId,
        Guid id,
        string name,
        int version,
        long revision,
        IReadOnlyDictionary<ActionClass, ApprovalMode> actionPolicyDefaults,
        TemplateBudget? budget,
        IReadOnlyList<RateLimit> rateLimits,
        IReadOnlyList<string> toolProfiles,
        string createdBy,
        DateTimeOffset createdAtUtc,
        string updatedBy,
        DateTimeOffset updatedAtUtc)
    {
        TenantId = tenantId;
        Id = id;
        Name = name;
        Version = version;
        Revision = revision;
        _actionPolicyDefaults = actionPolicyDefaults;
        Budget = budget;
        _rateLimits = rateLimits;
        _toolProfiles = toolProfiles;
        CreatedBy = createdBy;
        CreatedAtUtc = createdAtUtc;
        UpdatedBy = updatedBy;
        UpdatedAtUtc = updatedAtUtc;
    }

    public string TenantId { get; }

    public Guid Id { get; }

    public string Name { get; }

    public int Version { get; }

    /// <summary>Optimistic concurrency token for template updates.</summary>
    public long Revision { get; }

    public IReadOnlyDictionary<ActionClass, ApprovalMode> ActionPolicyDefaults => _actionPolicyDefaults;

    public TemplateBudget? Budget { get; }

    public IReadOnlyList<RateLimit> RateLimits => _rateLimits;

    public IReadOnlyList<string> ToolProfiles => _toolProfiles;

    public string CreatedBy { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public string UpdatedBy { get; }

    public DateTimeOffset UpdatedAtUtc { get; }

    public static EngagementTemplate Create(
        string tenantId,
        string name,
        IReadOnlyDictionary<ActionClass, ApprovalMode> actionPolicyDefaults,
        TemplateBudget? budget,
        IEnumerable<RateLimit> rateLimits,
        IEnumerable<string> toolProfiles,
        string actorId,
        DateTimeOffset createdAtUtc,
        Guid? id = null)
    {
        ValidateTenantAndActor(tenantId, actorId);
        ValidateName(name);
        var modes = ActionPolicy.ValidateModes(actionPolicyDefaults);

        return new EngagementTemplate(
            tenantId.Trim(),
            id ?? Guid.NewGuid(),
            name.Trim(),
            1,
            0,
            modes,
            budget,
            ValidateRateLimits(rateLimits),
            ValidateToolProfiles(toolProfiles),
            actorId.Trim(),
            createdAtUtc.ToUniversalTime(),
            actorId.Trim(),
            createdAtUtc.ToUniversalTime());
    }

    public static EngagementTemplate Rehydrate(
        string tenantId,
        Guid id,
        string name,
        int version,
        long revision,
        IReadOnlyDictionary<ActionClass, ApprovalMode> actionPolicyDefaults,
        TemplateBudget? budget,
        IReadOnlyList<RateLimit> rateLimits,
        IReadOnlyList<string> toolProfiles,
        string createdBy,
        DateTimeOffset createdAtUtc,
        string updatedBy,
        DateTimeOffset updatedAtUtc) =>
        new(
            tenantId,
            id,
            name,
            version,
            revision,
            actionPolicyDefaults,
            budget,
            rateLimits,
            toolProfiles,
            createdBy,
            createdAtUtc.ToUniversalTime(),
            updatedBy,
            updatedAtUtc.ToUniversalTime());

    public EngagementTemplate Update(
        string name,
        IReadOnlyDictionary<ActionClass, ApprovalMode> actionPolicyDefaults,
        TemplateBudget? budget,
        IEnumerable<RateLimit> rateLimits,
        IEnumerable<string> toolProfiles,
        string actorId,
        DateTimeOffset updatedAtUtc)
    {
        ValidateTenantAndActor(TenantId, actorId);
        ValidateName(name);
        var modes = ActionPolicy.ValidateModes(actionPolicyDefaults);

        return new EngagementTemplate(
            TenantId,
            Id,
            name.Trim(),
            Version + 1,
            Revision + 1,
            modes,
            budget,
            ValidateRateLimits(rateLimits),
            ValidateToolProfiles(toolProfiles),
            CreatedBy,
            CreatedAtUtc,
            actorId.Trim(),
            updatedAtUtc.ToUniversalTime());
    }

    private static RateLimit[] ValidateRateLimits(IEnumerable<RateLimit> rateLimits)
    {
        ArgumentNullException.ThrowIfNull(rateLimits);

        var result = rateLimits.ToArray();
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

    private static List<string> ValidateToolProfiles(IEnumerable<string> toolProfiles)
    {
        ArgumentNullException.ThrowIfNull(toolProfiles);

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in toolProfiles)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(profile, nameof(toolProfiles));
            var trimmed = profile.Trim();
            if (!ToolProfileRegex().IsMatch(trimmed) || ContainsCredentialKeyword(trimmed))
            {
                throw new ArgumentException(
                    $"Tool profile '{trimmed}' must be a simple registry identifier, not a credential or path.",
                    nameof(toolProfiles));
            }

            if (!seen.Add(trimmed))
            {
                throw new ArgumentException(
                    $"Duplicate tool profile '{trimmed}'.",
                    nameof(toolProfiles));
            }

            result.Add(trimmed);
        }

        return result;
    }

    private static void ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        if (name.Trim().Length > MaxNameLength)
        {
            throw new ArgumentException("Template name is too long.", nameof(name));
        }
    }

    private static void ValidateTenantAndActor(string tenantId, string actorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId, nameof(actorId));
        if (tenantId.Trim().Length > MaxTenantIdLength)
        {
            throw new ArgumentException("tenantId is too long.", nameof(tenantId));
        }

        if (actorId.Trim().Length > MaxActorIdLength)
        {
            throw new ArgumentException("actorId is too long.", nameof(actorId));
        }
    }

    private static readonly string[] CredentialKeywords =
    [
        "password",
        "passwd",
        "secret",
        "token",
        "apikey",
        "api-key",
        "api_key",
        "bearer",
        "credential",
        "private-key"
    ];

    private static bool ContainsCredentialKeyword(string value) =>
        CredentialKeywords.Any(keyword =>
            value.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(
        "^[A-Za-z0-9][A-Za-z0-9._:-]{0,199}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ToolProfileRegex();
}