using System.Text.Json;

using Trex.Application.Evidence;
using Trex.Domain.Evidence;

namespace Trex.Infrastructure.Evidence;

public sealed class EvidenceBlobRecord
{
    public string TenantId { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public byte[] Ciphertext { get; set; } = [];
    public string KeyId { get; set; } = string.Empty;
    public long PlaintextLength { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public EvidenceBlob ToDomain() => new(
        Sha256, Ciphertext, KeyId, PlaintextLength, CreatedAtUtc);
}

public sealed class EvidenceRecordRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string WorkerId { get; set; } = string.Empty;
    public Guid ToolId { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public int ToolVersion { get; set; }
    public string ActionName { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string TargetHost { get; set; } = string.Empty;
    public int TargetPort { get; set; }
    public EvidenceCaptureStatus Status { get; set; }
    public string? FailureReason { get; set; }
    public string? RequestContentType { get; set; }
    public string? RequestSha256 { get; set; }
    public long? RequestLength { get; set; }
    public string? RequestKeyId { get; set; }
    public EvidenceCaptureStatus? RequestStatus { get; set; }
    public string? RequestRedactionSummary { get; set; }
    public string? ResponseContentType { get; set; }
    public string? ResponseSha256 { get; set; }
    public long? ResponseLength { get; set; }
    public string? ResponseKeyId { get; set; }
    public EvidenceCaptureStatus? ResponseStatus { get; set; }
    public string? ResponseRedactionSummary { get; set; }
    public string LabelsJson { get; set; } = "[]";
    public DateTimeOffset CapturedAtUtc { get; set; }

    public static EvidenceRecordRecord FromDomain(EvidenceRecord record) => new()
    {
        Id = record.Id,
        TenantId = record.TenantId,
        EngagementId = record.EngagementId,
        WorkerId = record.WorkerId,
        ToolId = record.ToolId,
        ToolName = record.ToolName,
        ToolVersion = record.ToolVersion,
        ActionName = record.ActionName,
        CorrelationId = record.CorrelationId,
        TargetHost = record.TargetHost,
        TargetPort = record.TargetPort,
        Status = record.Status,
        FailureReason = record.FailureReason,
        RequestContentType = record.Request?.ContentType,
        RequestSha256 = record.Request?.Sha256,
        RequestLength = record.Request?.Length,
        RequestKeyId = record.Request?.KeyId,
        RequestStatus = record.Request?.Status,
        RequestRedactionSummary = record.Request?.RedactionSummary,
        ResponseContentType = record.Response?.ContentType,
        ResponseSha256 = record.Response?.Sha256,
        ResponseLength = record.Response?.Length,
        ResponseKeyId = record.Response?.KeyId,
        ResponseStatus = record.Response?.Status,
        ResponseRedactionSummary = record.Response?.RedactionSummary,
        LabelsJson = JsonSerializer.Serialize(record.Labels),
        CapturedAtUtc = record.CapturedAtUtc
    };

    public EvidenceRecord ToDomain() => EvidenceRecord.Rehydrate(
        Id,
        TenantId,
        EngagementId,
        WorkerId,
        ToolId,
        ToolName,
        ToolVersion,
        ActionName,
        CorrelationId,
        TargetHost,
        TargetPort,
        Status,
        FailureReason,
        ToReference(
            RequestContentType,
            RequestSha256,
            RequestLength,
            RequestKeyId,
            RequestStatus,
            RequestRedactionSummary),
        ToReference(
            ResponseContentType,
            ResponseSha256,
            ResponseLength,
            ResponseKeyId,
            ResponseStatus,
            ResponseRedactionSummary),
        JsonSerializer.Deserialize<string[]>(LabelsJson) ?? [],
        CapturedAtUtc);

    private static EvidenceContentReference? ToReference(
        string? contentType,
        string? sha256,
        long? length,
        string? keyId,
        EvidenceCaptureStatus? status,
        string? redactionSummary)
    {
        if (contentType is null
            || sha256 is null
            || length is null
            || keyId is null
            || status is null)
        {
            return null;
        }

        return new EvidenceContentReference(
            contentType,
            sha256,
            length.Value,
            keyId,
            status.Value,
            redactionSummary);
    }
}