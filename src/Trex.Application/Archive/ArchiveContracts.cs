using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Domain.Engagements;

namespace Trex.Application.Archive;

public sealed record ArchiveEvidenceItem(
    Guid EvidenceId,
    string Direction,
    string Sha256,
    long Length,
    string Status,
    string? RedactionSummary,
    string? Content);

public sealed record ArchiveFindingItem(
    Guid FindingId,
    string Title,
    string Summary,
    string OriginalClaim,
    string Status,
    decimal CvssScore,
    string? CweId,
    IReadOnlyList<string> EvidenceReferences);

public sealed record ArchiveRetestItem(
    Guid RetestId,
    Guid FindingId,
    string Result,
    DateTimeOffset RetestedAtUtc,
    string RoeReference,
    string Method,
    int ToolVersion);

public sealed record EngagementArchivePayload(
    int SchemaVersion,
    Guid ArchiveId,
    string TenantId,
    Guid EngagementId,
    string Name,
    EngagementState OriginalState,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ArchivedAtUtc,
    JsonElement? GraphSnapshot,
    IReadOnlyList<ArchiveFindingItem> Findings,
    IReadOnlyList<ArchiveRetestItem> Retests,
    IReadOnlyList<ArchiveEvidenceItem> Evidence,
    IReadOnlyList<string> Limitations);

public enum ArchiveStatus
{
    Verified,
    Restored,
    Failed
}

public sealed record EngagementArchive(
    Guid Id,
    string TenantId,
    Guid EngagementId,
    ArchiveStatus Status,
    string StoragePath,
    string CiphertextSha256,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? VerifiedAtUtc,
    DateTimeOffset? RestoredAtUtc,
    Guid? RestoredEngagementId,
    string? FailureReason);

public sealed record ArchiveRestoreResult(
    Guid ArchiveId,
    Guid EngagementId,
    bool AlreadyRestored);

public interface IArchiveRecordRepository
{
    Task AddAsync(EngagementArchive archive, CancellationToken cancellationToken = default);

    Task<EngagementArchive?> FindAsync(
        string tenantId,
        Guid archiveId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EngagementArchive>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(EngagementArchive archive, CancellationToken cancellationToken = default);
}

public interface IArchiveStore
{
    Task<string> WriteAsync(
        string tenantId,
        Guid archiveId,
        byte[] ciphertext,
        CancellationToken cancellationToken = default);

    Task<byte[]> ReadAsync(
        string tenantId,
        string storagePath,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string storagePath, CancellationToken cancellationToken = default);
}

public sealed class ArchiveBlockedException(string message) : Exception(message);

public sealed class ArchiveIntegrityException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public static class ArchiveJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false
    };
}