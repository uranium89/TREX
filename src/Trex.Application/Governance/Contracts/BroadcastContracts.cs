namespace Trex.Application.Governance.Contracts;

public sealed record BroadcastItem(
    string Id,
    string Kind,
    string Title,
    string Detail,
    string? Actor,
    DateTimeOffset OccurredAtUtc);

public sealed record BroadcastPage(
    IReadOnlyList<BroadcastItem> Items,
    string? NextCursor);