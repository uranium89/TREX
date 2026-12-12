namespace Trex.Application.Governance.Contracts;

public sealed record SessionEvent(
    string Id,
    string Stream,
    string Kind,
    string Title,
    string Detail,
    string? Actor,
    string? WorkerId,
    DateTimeOffset OccurredAtUtc);

public sealed record SessionWorker(
    string WorkerId,
    int EventCount,
    DateTimeOffset? LastSeenUtc);

/// <summary>
/// Derived live session view. Streams are built from persisted audit, planner, and redacted
/// trace records; the API never exposes raw model prompts or target payloads.
/// </summary>
public sealed record SessionStreamView(
    Guid EngagementId,
    IReadOnlyList<SessionWorker> Workers,
    IReadOnlyList<SessionEvent> MainAgent,
    IReadOnlyList<SessionEvent> Planner,
    IReadOnlyList<SessionEvent> SystemEvents,
    IReadOnlyList<SessionEvent> WorkerEvents,
    DateTimeOffset GeneratedAtUtc);