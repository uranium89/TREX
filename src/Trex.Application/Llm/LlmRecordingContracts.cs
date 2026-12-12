namespace Trex.Application.Llm;

public sealed record LlmCallRecordItem(
    Guid Id,
    Guid EngagementId,
    string EngagementName,
    string WorkerId,
    string? IntentId,
    string Outcome,
    string Excerpt,
    bool Truncated,
    string Provenance,
    DateTimeOffset CreatedAtUtc);

public sealed record LlmRecordingQuery(
    Guid? EngagementId = null,
    string? WorkerId = null,
    string? Q = null,
    int Page = 1,
    int PageSize = 20);

public sealed record LlmRecordingPage(
    IReadOnlyList<LlmCallRecordItem> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record LlmRecordingSummary(
    long ModelCalls,
    long FailedCalls,
    long TotalTokens,
    long ActiveWorkers,
    DateTimeOffset GeneratedAtUtc);

public interface ILlmRecordingCatalog
{
    Task<LlmRecordingPage> SearchAsync(
        string tenantId,
        LlmRecordingQuery query,
        CancellationToken cancellationToken = default);

    Task<LlmRecordingSummary> GetSummaryAsync(
        string tenantId,
        CancellationToken cancellationToken = default);
}