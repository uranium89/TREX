namespace Trex.Domain.Evidence;

/// <summary>
/// Completeness of a captured evidence item. <see cref="Truncated"/>, <see cref="Redacted"/>,
/// and <see cref="Partial"/> are always surfaced to callers; they never mean "complete".
/// </summary>
public enum EvidenceCaptureStatus
{
    Complete,
    Truncated,
    Redacted,
    Partial,
    Failed
}

public enum EvidenceDirection
{
    Request,
    Response,
    Artifact
}

/// <summary>
/// Content-addressed reference to one captured body. <see cref="Sha256"/> is the digest of
/// the redacted plaintext; the persisted blob is encrypted and referenced by the same key.
/// </summary>
public sealed record EvidenceContentReference(
    string ContentType,
    string Sha256,
    long Length,
    string KeyId,
    EvidenceCaptureStatus Status,
    string? RedactionSummary)
{
    public static EvidenceContentReference Create(
        string contentType,
        string sha256,
        long length,
        string keyId,
        EvidenceCaptureStatus status,
        string? redactionSummary = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType, nameof(contentType));
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256, nameof(sha256));
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId, nameof(keyId));
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("Evidence content must carry a SHA-256 digest.", nameof(sha256));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(length, 0);
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentException("Unknown evidence capture status.", nameof(status));
        }

        return new EvidenceContentReference(
            contentType.Trim(),
            sha256.ToLowerInvariant(),
            length,
            keyId.Trim(),
            status,
            redactionSummary);
    }
}

/// <summary>
/// Immutable evidence record linking captured request/response content to the engagement,
/// worker, tool version, action, and target. The record contains only references and
/// metadata; bodies live in the encrypted content store.
/// </summary>
public sealed record EvidenceRecord
{
    private EvidenceRecord()
    {
    }

    public Guid Id { get; private init; }

    public string TenantId { get; private init; } = string.Empty;

    public Guid EngagementId { get; private init; }

    public string WorkerId { get; private init; } = string.Empty;

    public Guid ToolId { get; private init; }

    public string ToolName { get; private init; } = string.Empty;

    public int ToolVersion { get; private init; }

    public string ActionName { get; private init; } = string.Empty;

    public string CorrelationId { get; private init; } = string.Empty;

    public string TargetHost { get; private init; } = string.Empty;

    public int TargetPort { get; private init; }

    public EvidenceCaptureStatus Status { get; private init; }

    public string? FailureReason { get; private init; }

    public EvidenceContentReference? Request { get; private init; }

    public EvidenceContentReference? Response { get; private init; }

    public IReadOnlyList<string> Labels { get; private init; } = [];

    public DateTimeOffset CapturedAtUtc { get; private init; }

    public bool IsComplete => Status == EvidenceCaptureStatus.Complete;

    public static EvidenceRecord Create(
        Guid id,
        string tenantId,
        Guid engagementId,
        string workerId,
        Guid toolId,
        string toolName,
        int toolVersion,
        string actionName,
        string correlationId,
        string targetHost,
        int targetPort,
        EvidenceCaptureStatus status,
        string? failureReason,
        EvidenceContentReference? request,
        EvidenceContentReference? response,
        IEnumerable<string>? labels,
        DateTimeOffset capturedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId, nameof(workerId));
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName, nameof(toolName));
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName, nameof(actionName));
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId, nameof(correlationId));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetHost, nameof(targetHost));
        if (engagementId == Guid.Empty || toolId == Guid.Empty)
        {
            throw new ArgumentException("Evidence requires an engagement and tool id.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(toolVersion, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(targetPort, 65535);
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentException("Unknown evidence status.", nameof(status));
        }

        if (status is EvidenceCaptureStatus.Failed or EvidenceCaptureStatus.Partial
            && string.IsNullOrWhiteSpace(failureReason))
        {
            throw new ArgumentException(
                "A failed or partial capture must explain why.",
                nameof(failureReason));
        }

        if (status == EvidenceCaptureStatus.Complete
            && (request is null || response is null))
        {
            throw new ArgumentException(
                "A complete capture requires both request and response references.");
        }

        return new EvidenceRecord
        {
            Id = id,
            TenantId = tenantId.Trim(),
            EngagementId = engagementId,
            WorkerId = workerId.Trim(),
            ToolId = toolId,
            ToolName = toolName.Trim(),
            ToolVersion = toolVersion,
            ActionName = actionName.Trim(),
            CorrelationId = correlationId.Trim(),
            TargetHost = targetHost.Trim(),
            TargetPort = targetPort,
            Status = status,
            FailureReason = failureReason,
            Request = request,
            Response = response,
            Labels = (labels ?? []).Where(label => !string.IsNullOrWhiteSpace(label))
                .Select(label => label.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            CapturedAtUtc = capturedAtUtc.ToUniversalTime()
        };
    }

    public static EvidenceRecord Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        string workerId,
        Guid toolId,
        string toolName,
        int toolVersion,
        string actionName,
        string correlationId,
        string targetHost,
        int targetPort,
        EvidenceCaptureStatus status,
        string? failureReason,
        EvidenceContentReference? request,
        EvidenceContentReference? response,
        IReadOnlyList<string> labels,
        DateTimeOffset capturedAtUtc) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            EngagementId = engagementId,
            WorkerId = workerId,
            ToolId = toolId,
            ToolName = toolName,
            ToolVersion = toolVersion,
            ActionName = actionName,
            CorrelationId = correlationId,
            TargetHost = targetHost,
            TargetPort = targetPort,
            Status = status,
            FailureReason = failureReason,
            Request = request,
            Response = response,
            Labels = labels,
            CapturedAtUtc = capturedAtUtc.ToUniversalTime()
        };
}