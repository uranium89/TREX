using Trex.Application.Evidence;

namespace Trex.Infrastructure.Evidence;

public sealed class RecordedHttpFlowRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; set; }
    public string Host { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long ResponseSizeBytes { get; set; }
    public string RedactedRequestHeaders { get; set; } = string.Empty;
    public string RedactedRequestBodyPreview { get; set; } = string.Empty;
    public string RedactedResponseHeaders { get; set; } = string.Empty;
    public string RedactedResponseBodyPreview { get; set; } = string.Empty;
    public Guid? EvidenceId { get; set; }
    public string Sha256Hash { get; set; } = string.Empty;

    public static RecordedHttpFlowRecord FromDomain(RecordedHttpFlow flow) => new()
    {
        Id = flow.Id,
        TenantId = flow.TenantId,
        EngagementId = flow.EngagementId,
        Source = flow.Source,
        TimestampUtc = flow.TimestampUtc,
        Host = flow.Host,
        Method = flow.Method,
        Url = flow.Url,
        Path = flow.Path,
        StatusCode = flow.StatusCode,
        ContentType = flow.ContentType,
        ResponseSizeBytes = flow.ResponseSizeBytes,
        RedactedRequestHeaders = flow.RedactedRequestHeaders,
        RedactedRequestBodyPreview = flow.RedactedRequestBodyPreview,
        RedactedResponseHeaders = flow.RedactedResponseHeaders,
        RedactedResponseBodyPreview = flow.RedactedResponseBodyPreview,
        EvidenceId = flow.EvidenceId,
        Sha256Hash = flow.Sha256Hash
    };

    public RecordedHttpFlow ToDomain() => new(
        Id,
        TenantId,
        EngagementId,
        Source,
        TimestampUtc,
        Host,
        Method,
        Url,
        Path,
        StatusCode,
        ContentType,
        ResponseSizeBytes,
        RedactedRequestHeaders,
        RedactedRequestBodyPreview,
        RedactedResponseHeaders,
        RedactedResponseBodyPreview,
        EvidenceId,
        Sha256Hash);
}