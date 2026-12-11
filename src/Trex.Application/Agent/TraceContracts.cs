using Trex.Domain.Agent;

namespace Trex.Application.Agent;

public sealed record TraceOptions
{
    public TimeSpan Retention { get; init; } = TimeSpan.FromDays(30);

    public int MaxPageSize { get; init; } = 50;

    public int ExcerptLength { get; init; } = 500;

    public TraceOptions Validate()
    {
        if (Retention <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("Trace retention must be positive.");
        }

        if (MaxPageSize is < 1 or > 200)
        {
            throw new InvalidOperationException("Trace MaxPageSize must be between 1 and 200.");
        }

        if (ExcerptLength is < 64 or > 2000)
        {
            throw new InvalidOperationException("Trace excerpt length must be between 64 and 2000.");
        }

        return this;
    }
}

public sealed record TraceSearchQuery(
    int? Limit = null,
    DateTimeOffset? Before = null,
    Guid? IntentId = null,
    string? WorkerId = null,
    string? Tool = null,
    TraceSource? Source = null,
    string? Search = null);

public sealed record TraceItem(
    Guid Id,
    Guid? IntentId,
    string WorkerId,
    string? ToolName,
    TraceSource Source,
    TraceOutcome Outcome,
    string Excerpt,
    bool Truncated,
    string Provenance,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record TraceDetail(
    Guid Id,
    Guid? IntentId,
    string WorkerId,
    string? ToolName,
    TraceSource Source,
    TraceOutcome Outcome,
    string Content,
    bool Truncated,
    string Provenance,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record TracePage(
    IReadOnlyList<TraceItem> Items,
    bool HasMore,
    string? NextCursor,
    string Note);

public sealed record TraceRepositoryPage(
    IReadOnlyList<ExecutionTrace> Items,
    bool HasMore);

public interface ITraceRepository
{
    Task AddAsync(ExecutionTrace trace, CancellationToken cancellationToken = default);

    Task<TraceRepositoryPage> SearchAsync(
        string tenantId,
        Guid engagementId,
        TraceSearchQuery query,
        int limit,
        CancellationToken cancellationToken = default);

    Task<ExecutionTrace?> GetAsync(
        string tenantId,
        Guid engagementId,
        Guid traceId,
        CancellationToken cancellationToken = default);

    Task<int> PurgeExpiredAsync(
        string tenantId,
        Guid engagementId,
        DateTimeOffset beforeUtc,
        CancellationToken cancellationToken = default);
}