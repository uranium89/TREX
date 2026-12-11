using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Audit;

/// <summary>
/// Validates, redacts, and appends audit records. Failures are always surfaced: callers that
/// perform safety-critical work must append before committing the action and must not
/// swallow <see cref="AuditWriteFailedException"/>.
/// </summary>
public sealed class AuditService
{
    private const int MaxTenantIdLength = 64;
    private const int MaxEngagementIdLength = 100;
    private const int MaxActorIdLength = 200;
    private const int MaxCorrelationIdLength = 200;
    private const int MaxActionLength = 200;
    private const int MaxReasonLength = 2000;
    private const string TruncatedSuffix = " [truncated]";

    private readonly IAuditLog _auditLog;
    private readonly IClock _clock;

    public AuditService(IAuditLog auditLog, IClock clock)
    {
        _auditLog = auditLog ?? throw new ArgumentNullException(nameof(auditLog));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<AuditEntry> AppendAsync(
        AuditEntryDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var sanitized = Sanitize(draft);

        try
        {
            return await _auditLog.AppendAsync(sanitized, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new AuditWriteFailedException(
                "Audit record could not be persisted; the safety-critical operation must not continue.",
                exception);
        }
    }

    public Task<IReadOnlyList<AuditEntry>> ReadAsync(
        string tenantId,
        string? engagementId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return _auditLog.ReadAsync(tenantId, engagementId, cancellationToken);
    }

    public Task<AuditVerificationResult> VerifyAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return _auditLog.VerifyAsync(tenantId, cancellationToken);
    }

    private AuditEntryDraft Sanitize(AuditEntryDraft draft)
    {
        var occurredAt = draft.OccurredAtUtc == default ? _clock.UtcNow : draft.OccurredAtUtc;

        return draft with
        {
            TenantId = Required(draft.TenantId, nameof(draft.TenantId), MaxTenantIdLength),
            EngagementId = Optional(draft.EngagementId, MaxEngagementIdLength),
            ActorId = Required(draft.ActorId, nameof(draft.ActorId), MaxActorIdLength),
            Action = Required(
                AuditRedactor.Redact(draft.Action),
                nameof(draft.Action),
                MaxActionLength),
            CorrelationId = Required(draft.CorrelationId, nameof(draft.CorrelationId), MaxCorrelationIdLength),
            Reason = Truncate(AuditRedactor.Redact(draft.Reason), MaxReasonLength),
            OccurredAtUtc = occurredAt.ToUniversalTime()
        };
    }

    private static string Required(string? value, string name, int maxLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{name} must be at most {maxLength} characters.", name);
        }

        return trimmed;
    }

    private static string? Optional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length <= maxLength)
        {
            return trimmed;
        }

        var keep = maxLength - TruncatedSuffix.Length;
        return string.Concat(trimmed.AsSpan(0, keep), TruncatedSuffix);
    }
}