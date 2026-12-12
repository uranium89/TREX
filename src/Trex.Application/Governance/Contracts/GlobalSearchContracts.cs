namespace Trex.Application.Governance.Contracts;

/// <summary>
/// One tenant-scoped quick-search hit. Routes never carry evidence, RoE text, or credentials.
/// </summary>
public sealed record GlobalSearchResultItem(
    string Kind,
    string Id,
    string Title,
    string Subtitle,
    string Route);

public sealed record GlobalSearchResponse(IReadOnlyList<GlobalSearchResultItem> Items);

public sealed record PendingApprovalCount(int PendingCount);
