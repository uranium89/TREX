using System.Text.RegularExpressions;

using Microsoft.Extensions.AI;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Llm;
using Trex.Application.Time;
using Trex.Domain.Agent;
using Trex.Domain.Audit;

namespace Trex.Application.Agent;

/// <summary>
/// Persists redacted, bounded traces and exposes tenant/engagement-scoped search. Trace
/// content is untrusted data; callers must not treat it as instructions.
/// </summary>
public sealed partial class TraceService
{
    private readonly ITraceRepository _repository;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly TraceOptions _options;

    public TraceService(
        ITraceRepository repository,
        AuditService audit,
        IClock clock,
        TraceOptions options)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
    }

    public async Task<ExecutionTrace> AppendAsync(
        string tenantId,
        Guid engagementId,
        Guid? intentId,
        string workerId,
        string? toolName,
        TraceSource source,
        TraceOutcome outcome,
        string content,
        string provenance,
        CancellationToken cancellationToken = default)
    {
        var redacted = Redact(content);
        var trace = ExecutionTrace.Create(
            tenantId,
            engagementId,
            intentId,
            workerId,
            toolName,
            source,
            outcome,
            redacted,
            provenance,
            _clock.UtcNow,
            _options.Retention);

        await _repository.AddAsync(trace, cancellationToken).ConfigureAwait(false);
        return trace;
    }

    public async Task<TracePage> SearchAsync(
        string tenantId,
        Guid engagementId,
        TraceSearchQuery query,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(actor);

        var limit = Math.Clamp(query.Limit ?? _options.MaxPageSize, 1, _options.MaxPageSize);
        var page = await _repository
            .SearchAsync(tenantId, engagementId, query, limit, cancellationToken)
            .ConfigureAwait(false);

        var items = page.Items.Select(ToItem).ToArray();
        var next = page.HasMore && page.Items.Count > 0
            ? page.Items[^1].CreatedAtUtc.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;

        await AuditAccessAsync(
            tenantId,
            engagementId,
            actor,
            "trace.searched",
            $"Trace search returned {items.Length} items (limit {limit}).",
            correlationId,
            cancellationToken).ConfigureAwait(false);

        return new TracePage(
            items,
            page.HasMore,
            next,
            "Results are tenant/engagement scoped, redacted, retention-bounded, and may be partial.");
    }

    public async Task<TraceDetail?> GetAsync(
        string tenantId,
        Guid engagementId,
        Guid traceId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var trace = await _repository
            .GetAsync(tenantId, engagementId, traceId, cancellationToken)
            .ConfigureAwait(false);

        if (trace is null || trace.IsExpiredAt(_clock.UtcNow))
        {
            return null;
        }

        await AuditAccessAsync(
            tenantId,
            engagementId,
            actor,
            "trace.accessed",
            $"Trace {trace.Id} accessed.",
            correlationId,
            cancellationToken).ConfigureAwait(false);

        return new TraceDetail(
            trace.Id,
            trace.IntentId,
            trace.WorkerId,
            trace.ToolName,
            trace.Source,
            trace.Outcome,
            trace.Content,
            trace.Truncated,
            trace.Provenance,
            trace.CreatedAtUtc,
            trace.ExpiresAtUtc);
    }

    public async Task<UntrustedContent?> FormatForModelAsync(
        string tenantId,
        Guid engagementId,
        Guid traceId,
        CancellationToken cancellationToken = default)
    {
        var trace = await _repository
            .GetAsync(tenantId, engagementId, traceId, cancellationToken)
            .ConfigureAwait(false);

        if (trace is null || trace.IsExpiredAt(_clock.UtcNow))
        {
            return null;
        }

        return UntrustedContentPolicy.Frame(
            $"trace:{trace.Id:D}",
            trace.Content,
            maxLength: ExecutionTrace.MaxContentLength);
    }

    public Task<int> PurgeExpiredAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.PurgeExpiredAsync(tenantId, engagementId, _clock.UtcNow, cancellationToken);

    private TraceItem ToItem(ExecutionTrace trace)
    {
        var excerpt = trace.Content.Length <= _options.ExcerptLength
            ? trace.Content
            : string.Concat(
                trace.Content.AsSpan(0, _options.ExcerptLength - 32),
                "\n[EXCERPT_TRUNCATED]");

        return new TraceItem(
            trace.Id,
            trace.IntentId,
            trace.WorkerId,
            trace.ToolName,
            trace.Source,
            trace.Outcome,
            excerpt,
            trace.Truncated || trace.Content.Length > _options.ExcerptLength,
            trace.Provenance,
            trace.CreatedAtUtc,
            trace.ExpiresAtUtc);
    }

    private static string Redact(string? content)
    {
        var redacted = AuditRedactor.Redact(content) ?? string.Empty;
        redacted = EmailRegex().Replace(redacted, "[REDACTED_EMAIL]");
        return redacted;
    }

    private Task<AuditEntry> AuditAccessAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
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
                Outcome = AuditOutcome.Allowed,
                Reason = reason
            },
            cancellationToken);

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();
}