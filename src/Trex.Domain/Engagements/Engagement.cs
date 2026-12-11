using Trex.Domain.Audit;

namespace Trex.Domain.Engagements;

/// <summary>
/// Engagement lifecycle aggregate. All transitions pass through
/// <see cref="EngagementStateMachine"/>; there is no public state setter.
/// </summary>
public sealed class Engagement
{
    private const int MaxTenantIdLength = 64;
    private const int MaxNameLength = 200;
    private const int MaxActorIdLength = 200;
    private const int MaxCorrelationIdLength = 200;
    private readonly List<EngagementTransitionRecord> _transitions = [];

    private Engagement(
        string tenantId,
        Guid id,
        string name,
        EngagementState state,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string createdBy,
        long version,
        Guid? templateId,
        int? templateVersion)
    {
        TenantId = tenantId;
        Id = id;
        Name = name;
        State = state;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        CreatedBy = createdBy;
        Version = version;
        TemplateId = templateId;
        TemplateVersion = templateVersion;
    }

    public string TenantId { get; }

    public Guid Id { get; }

    public string Name { get; }

    public EngagementState State { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public string CreatedBy { get; }

    /// <summary>Template that seeded this engagement, if any. Never an authorization.</summary>
    public Guid? TemplateId { get; }

    /// <summary>Exact template version captured at creation time.</summary>
    public int? TemplateVersion { get; }

    /// <summary>Optimistic concurrency token incremented by every accepted transition.</summary>
    public long Version { get; private set; }

    /// <summary>Transitions accepted since load; used to append audit records.</summary>
    public IReadOnlyList<EngagementTransitionRecord> Transitions => _transitions;

    public static Engagement Create(
        string tenantId,
        string name,
        string actorId,
        AuditActorCategory actorCategory,
        DateTimeOffset createdAtUtc,
        string correlationId,
        Guid? id = null,
        Guid? templateId = null,
        int? templateVersion = null)
    {
        ValidateIdentifier(tenantId, nameof(tenantId), MaxTenantIdLength);
        ValidateIdentifier(actorId, nameof(actorId), MaxActorIdLength);
        ValidateIdentifier(correlationId, nameof(correlationId), MaxCorrelationIdLength);
        ValidateName(name);
        ValidateTemplateReference(templateId, templateVersion);
        _ = actorCategory;

        var now = createdAtUtc.ToUniversalTime();
        return new Engagement(
            tenantId,
            id ?? Guid.NewGuid(),
            name.Trim(),
            EngagementState.Draft,
            now,
            now,
            actorId,
            0,
            templateId,
            templateVersion);
    }

    /// <summary>Rehydrates persisted state. No transition history is reconstructed here.</summary>
    public static Engagement Rehydrate(
        string tenantId,
        Guid id,
        string name,
        EngagementState state,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string createdBy,
        long version,
        Guid? templateId = null,
        int? templateVersion = null)
    {
        ValidateIdentifier(tenantId, nameof(tenantId), MaxTenantIdLength);
        ValidateName(name);
        ValidateIdentifier(createdBy, nameof(createdBy), MaxActorIdLength);
        ValidateTemplateReference(templateId, templateVersion);
        ArgumentOutOfRangeException.ThrowIfNegative(version);

        return new Engagement(
            tenantId,
            id,
            name.Trim(),
            state,
            createdAtUtc.ToUniversalTime(),
            updatedAtUtc.ToUniversalTime(),
            createdBy,
            version,
            templateId,
            templateVersion);
    }

    private static void ValidateTemplateReference(Guid? templateId, int? templateVersion)
    {
        if (templateId is null && templateVersion is null)
        {
            return;
        }

        if (templateId is null || templateVersion is null || templateVersion < 1)
        {
            throw new ArgumentException(
                "Template id and a positive template version must be provided together.",
                nameof(templateId));
        }
    }

    public EngagementTransitionRecord Apply(
        EngagementTransitionKind kind,
        string actorId,
        AuditActorCategory actorCategory,
        DateTimeOffset occurredAtUtc,
        string correlationId,
        string? reason = null,
        IEngagementAuthorization? authorization = null)
    {
        ValidateIdentifier(actorId, nameof(actorId), MaxActorIdLength);
        ValidateIdentifier(correlationId, nameof(correlationId), MaxCorrelationIdLength);

        var target = EngagementStateMachine.TargetOrThrow(State, kind);
        var instant = occurredAtUtc.ToUniversalTime();

        if (kind is EngagementTransitionKind.Start or EngagementTransitionKind.Resume)
        {
            if (authorization is null)
            {
                throw new AuthorizationMissingException(
                    "An engagement cannot run without an approved Rules of Engagement authorization.");
            }

            if (!authorization.IsValidAt(instant))
            {
                throw new AuthorizationMissingException(
                    $"Authorization '{authorization.AuthorizationReference}' is not valid at {instant:O}.");
            }
        }

        var record = new EngagementTransitionRecord(
            Version + 1,
            State,
            target,
            kind,
            actorId,
            actorCategory,
            instant,
            correlationId,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());

        State = target;
        Version++;
        UpdatedAtUtc = instant;
        _transitions.Add(record);
        return record;
    }

    private static void ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        if (name.Trim().Length > MaxNameLength)
        {
            throw new ArgumentException($"name must be at most {MaxNameLength} characters.", nameof(name));
        }
    }

    private static void ValidateIdentifier(string? value, string parameterName, int maxLength)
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