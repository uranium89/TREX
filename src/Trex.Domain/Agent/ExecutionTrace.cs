using Trex.Domain.Graph;

namespace Trex.Domain.Agent;

public enum TraceSource
{
    Worker,
    Tool,
    Model,
    System
}

public enum TraceOutcome
{
    Info,
    Allowed,
    Denied,
    Failed
}

/// <summary>
/// One redacted execution trace. Content is bounded, tenant/engagement scoped, and has an
/// explicit retention expiry. Raw transcripts are never treated as trusted instructions.
/// </summary>
public sealed class ExecutionTrace
{
    public const int MaxContentLength = 16_000;

    private ExecutionTrace(
        string tenantId,
        Guid engagementId,
        Guid id,
        Guid? intentId,
        string workerId,
        string? toolName,
        TraceSource source,
        TraceOutcome outcome,
        string content,
        string provenance,
        bool truncated,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        Id = id;
        IntentId = intentId;
        WorkerId = workerId;
        ToolName = toolName;
        Source = source;
        Outcome = outcome;
        Content = content;
        Provenance = provenance;
        Truncated = truncated;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid Id { get; }

    public Guid? IntentId { get; }

    public string WorkerId { get; }

    public string? ToolName { get; }

    public TraceSource Source { get; }

    public TraceOutcome Outcome { get; }

    public string Content { get; }

    public string Provenance { get; }

    public bool Truncated { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset ExpiresAtUtc { get; }

    public bool IsExpiredAt(DateTimeOffset instant) => instant.ToUniversalTime() >= ExpiresAtUtc;

    public static ExecutionTrace Create(
        string tenantId,
        Guid engagementId,
        Guid? intentId,
        string workerId,
        string? toolName,
        TraceSource source,
        TraceOutcome outcome,
        string content,
        string provenance,
        DateTimeOffset createdAtUtc,
        TimeSpan retention)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId, nameof(workerId));
        ArgumentException.ThrowIfNullOrWhiteSpace(provenance, nameof(provenance));
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention), "Trace retention must be positive.");
        }

        if (!Enum.IsDefined(source) || !Enum.IsDefined(outcome))
        {
            throw new ArgumentException("Unknown trace source or outcome.");
        }

        if (workerId.Trim().Length > 200 || provenance.Trim().Length > 1000)
        {
            throw new ArgumentException("Trace metadata is too long.");
        }

        if (toolName is not null && toolName.Trim().Length > 200)
        {
            throw new ArgumentException("Trace tool name is too long.", nameof(toolName));
        }

        var normalized = content ?? string.Empty;
        var truncated = normalized.Length > MaxContentLength;
        if (truncated)
        {
            normalized = string.Concat(
                normalized.AsSpan(0, MaxContentLength - 40),
                $"\n[TRACE_TRUNCATED original={normalized.Length}]");
        }

        var created = createdAtUtc.ToUniversalTime();
        var id = GraphIdentity.Create(
            tenantId,
            engagementId.ToString("D"),
            "trace",
            Guid.NewGuid().ToString("N"));

        return new ExecutionTrace(
            tenantId.Trim(),
            engagementId,
            id,
            intentId,
            workerId.Trim(),
            string.IsNullOrWhiteSpace(toolName) ? null : toolName.Trim(),
            source,
            outcome,
            normalized,
            provenance.Trim(),
            truncated,
            created,
            created.Add(retention));
    }

    public static ExecutionTrace Rehydrate(
        string tenantId,
        Guid engagementId,
        Guid id,
        Guid? intentId,
        string workerId,
        string? toolName,
        TraceSource source,
        TraceOutcome outcome,
        string content,
        string provenance,
        bool truncated,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc) =>
        new(
            tenantId,
            engagementId,
            id,
            intentId,
            workerId,
            toolName,
            source,
            outcome,
            content,
            provenance,
            truncated,
            createdAtUtc.ToUniversalTime(),
            expiresAtUtc.ToUniversalTime());
}