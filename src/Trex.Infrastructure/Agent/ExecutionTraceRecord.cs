using Trex.Domain.Agent;

namespace Trex.Infrastructure.Agent;

public sealed class ExecutionTraceRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid Id { get; set; }
    public Guid? IntentId { get; set; }
    public string WorkerId { get; set; } = string.Empty;
    public string? ToolName { get; set; }
    public TraceSource Source { get; set; }
    public TraceOutcome Outcome { get; set; }
    public string Content { get; set; } = string.Empty;
    public string Provenance { get; set; } = string.Empty;
    public bool Truncated { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }

    public static ExecutionTraceRecord FromDomain(ExecutionTrace trace) => new()
    {
        TenantId = trace.TenantId,
        EngagementId = trace.EngagementId,
        Id = trace.Id,
        IntentId = trace.IntentId,
        WorkerId = trace.WorkerId,
        ToolName = trace.ToolName,
        Source = trace.Source,
        Outcome = trace.Outcome,
        Content = trace.Content,
        Provenance = trace.Provenance,
        Truncated = trace.Truncated,
        CreatedAtUtc = trace.CreatedAtUtc,
        ExpiresAtUtc = trace.ExpiresAtUtc
    };

    public ExecutionTrace ToDomain() => ExecutionTrace.Rehydrate(
        TenantId,
        EngagementId,
        Id,
        IntentId,
        WorkerId,
        ToolName,
        Source,
        Outcome,
        Content,
        Provenance,
        Truncated,
        CreatedAtUtc,
        ExpiresAtUtc);
}