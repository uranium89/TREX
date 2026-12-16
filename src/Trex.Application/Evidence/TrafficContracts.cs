using Trex.Domain.Evidence;

namespace Trex.Application.Evidence;

public sealed record RecordedHttpFlow(
    Guid Id,
    string TenantId,
    Guid EngagementId,
    string Source,
    DateTimeOffset TimestampUtc,
    string Host,
    string Method,
    string Url,
    string Path,
    int StatusCode,
    string ContentType,
    long ResponseSizeBytes,
    string RedactedRequestHeaders,
    string RedactedRequestBodyPreview,
    string RedactedResponseHeaders,
    string RedactedResponseBodyPreview,
    Guid? EvidenceId,
    string Sha256Hash);

public sealed record TrafficFlowQuery(
    Guid? EngagementId = null,
    string? Host = null,
    string? Method = null,
    string? Path = null,
    string? BodyKeyword = null,
    int? Status = null,
    string? StatusClass = null,
    long? MinBytes = null,
    long? MaxBytes = null,
    int Page = 1,
    int PageSize = 50);

public sealed record TrafficFlowPage(
    IReadOnlyList<RecordedHttpFlow> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record TrafficIngestEntry(
    string Method,
    string Url,
    string Host,
    int Port,
    int StatusCode,
    string ContentType,
    long ResponseSizeBytes,
    IReadOnlyDictionary<string, string> RequestHeaders,
    string? RequestBody,
    IReadOnlyDictionary<string, string> ResponseHeaders,
    string? ResponseBody,
    string Source = "BrowserExtension",
    DateTimeOffset? TimestampUtc = null);

public sealed record TrafficIngestRequest(
    Guid EngagementId,
    IReadOnlyList<TrafficIngestEntry> Flows);

public sealed record TrafficStatusView(
    bool Recording,
    int Port,
    long TotalRecords);

public sealed record LinkTrafficToFindingRequest(
    IReadOnlyList<Guid> FlowIds,
    Guid FindingId,
    string? Quote = null);

public sealed record TrafficDetailView(
    RecordedHttpFlow Flow,
    bool Raw,
    string RequestHeaders,
    string RequestBody,
    string ResponseHeaders,
    string ResponseBody);

public interface ITrafficFlowRepository
{
    Task AddRangeAsync(
        IReadOnlyList<RecordedHttpFlow> flows,
        CancellationToken cancellationToken = default);

    Task<TrafficFlowPage> SearchAsync(
        string tenantId,
        TrafficFlowQuery query,
        CancellationToken cancellationToken = default);

    Task<RecordedHttpFlow?> FindAsync(
        string tenantId,
        Guid flowId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(
        RecordedHttpFlow flow,
        CancellationToken cancellationToken = default);

    Task<int> DeleteByHostAsync(
        string tenantId,
        string host,
        CancellationToken cancellationToken = default);

    Task<int> PurgeAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<long> CountAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordedHttpFlow>> ListAsync(
        string tenantId,
        IReadOnlyList<Guid> flowIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Distinct engagement ids of the flows matching an optional exact host. Used to check
    /// legal holds against every flow, not just one page.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListEngagementIdsAsync(
        string tenantId,
        string? host,
        CancellationToken cancellationToken = default);
}