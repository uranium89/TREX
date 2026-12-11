using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;

namespace Trex.Application.Evidence;

public enum EvidenceAccessLevel
{
    Redacted,
    Raw
}

/// <summary>
/// Privileged access configuration. Redacted content is readable by authenticated actors;
/// raw-level access requires an explicit actor allowlist. Removing an actor revokes access
/// on the next process configuration load. Raw originals are never retained, so "Raw" means
/// the stored (already redacted) content with an elevated audit trail.
/// </summary>
public sealed record EvidenceAccessOptions
{
    public IReadOnlySet<string> RawAccessActorIds { get; init; } =
        new HashSet<string>(StringComparer.Ordinal);
}

public interface IEvidenceAccessPolicy
{
    bool IsAllowed(EvidenceAccessLevel level, ActorContext actor);
}

public sealed class ConfiguredEvidenceAccessPolicy(EvidenceAccessOptions options)
    : IEvidenceAccessPolicy
{
    private readonly HashSet<string> _rawActors = new(
        options?.RawAccessActorIds ?? new HashSet<string>(),
        StringComparer.Ordinal);

    public bool IsAllowed(EvidenceAccessLevel level, ActorContext actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return level switch
        {
            EvidenceAccessLevel.Redacted => true,
            EvidenceAccessLevel.Raw => _rawActors.Contains(actor.Id),
            _ => false
        };
    }
}

public sealed class EvidenceAccessDeniedException(string message) : Exception(message);

/// <summary>
/// The only service for reading captured evidence. Every read is authorized and audited;
/// audit failure fails closed. Content itself is never written to audit or logs.
/// </summary>
public sealed class EvidenceAccessService
{
    private readonly IEvidenceReader _reader;
    private readonly IEvidenceAccessPolicy _policy;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public EvidenceAccessService(
        IEvidenceReader reader,
        IEvidenceAccessPolicy policy,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<EvidenceContent> ReadAsync(
        string tenantId,
        Guid engagementId,
        Guid evidenceId,
        EvidenceDirection direction,
        EvidenceAccessLevel level,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);

        if (!_policy.IsAllowed(level, actor))
        {
            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "evidence.access.denied",
                $"Evidence {evidenceId:D} {direction} access at level {level} was denied.",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw new EvidenceAccessDeniedException(
                $"Actor '{actor.Id}' is not permitted {level} evidence access.");
        }

        try
        {
            var content = await _reader
                .ReadAsync(tenantId, engagementId, evidenceId, direction, cancellationToken)
                .ConfigureAwait(false);

            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "evidence.accessed",
                $"Evidence {evidenceId:D} {direction} read at level {level}; captureStatus={content.Status}.",
                correlationId,
                AuditOutcome.Allowed,
                cancellationToken).ConfigureAwait(false);
            return content;
        }
        catch (EvidenceReadException exception)
        {
            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "evidence.access.denied",
                $"Evidence {evidenceId:D} {direction} could not be read: {exception.Message}",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}