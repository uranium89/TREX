namespace Trex.Application.Tools;

public sealed record ToolExecutionItem(
    Guid Id,
    Guid EngagementId,
    string EngagementName,
    Guid? IntentId,
    string ToolName,
    string Status,
    string Target,
    int? ExitCode,
    long? DurationMs,
    string? ImageDigest,
    string RedactedArgs,
    string RedactedOutputExcerpt,
    DateTimeOffset StartedAtUtc);

public sealed record ToolExecutionQuery(
    Guid? EngagementId = null,
    string? Tool = null,
    string? Status = null,
    string? Q = null,
    int Page = 1,
    int PageSize = 25);

public sealed record ToolExecutionPage(
    IReadOnlyList<ToolExecutionItem> Items,
    int Total,
    int Page,
    int PageSize);

public interface IToolExecutionCatalog
{
    Task<ToolExecutionPage> SearchAsync(
        string tenantId,
        ToolExecutionQuery query,
        CancellationToken cancellationToken = default);
}