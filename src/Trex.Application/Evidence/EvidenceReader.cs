using System.Security.Cryptography;
using System.Text;

using Trex.Application.Evidence;
using Trex.Application.Identity;
using Trex.Domain.Evidence;

namespace Trex.Application.Evidence;

public sealed record EvidenceContent(
    Guid EvidenceId,
    Guid EngagementId,
    EvidenceDirection Direction,
    string Content,
    string Sha256,
    long Length,
    EvidenceCaptureStatus Status,
    string? TargetHost = null,
    int? TargetPort = null,
    string? WorkerId = null,
    string? ToolName = null);

public sealed class EvidenceReadException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface IEvidenceReader
{
    Task<EvidenceContent> ReadAsync(
        string tenantId,
        Guid engagementId,
        Guid evidenceId,
        EvidenceDirection direction,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads decrypted evidence and re-verifies its SHA-256 before returning content. Any
/// mismatch, missing blob, wrong tenant/engagement, encryption failure, or non-UTF-8 body is
/// a hard failure; callers must not use unverified evidence for a finding.
/// </summary>
public sealed class EvidenceReader(
    IEvidenceRepository repository,
    IEvidenceBlobStore blobs,
    IEvidenceProtector protector,
    ITenantContext? tenant = null) : IEvidenceReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public async Task<EvidenceContent> ReadAsync(
        string tenantId,
        Guid engagementId,
        Guid evidenceId,
        EvidenceDirection direction,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        TenantGuard.Ensure(tenant, tenantId);

        var record = await repository.FindAsync(tenantId, evidenceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EvidenceReadException("Evidence record does not exist.");
        if (record.EngagementId != engagementId)
        {
            throw new EvidenceReadException("Evidence belongs to a different engagement.");
        }

        if (record.Status == EvidenceCaptureStatus.Failed)
        {
            throw new EvidenceReadException("Evidence capture failed; no content is available.");
        }

        var reference = direction switch
        {
            EvidenceDirection.Request => record.Request,
            EvidenceDirection.Response => record.Response,
            _ => throw new EvidenceReadException("Only request and response evidence can be verified.")
        };
        if (reference is null)
        {
            throw new EvidenceReadException($"No {direction} content was captured for this evidence.");
        }

        var blob = await blobs.FindAsync(tenantId, reference.Sha256, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EvidenceReadException("Evidence content is missing from the blob store.");

        // Blobs are content-addressed per tenant, so the associated data binds tenant and
        // hash. Evidence stored before this binding used the evidence id and direction;
        // that legacy form is still accepted on read so old evidence stays decryptable.
        var associatedData = $"{tenantId}|{reference.Sha256}";
        var legacyAssociatedData = $"{tenantId}|{engagementId:D}|{evidenceId:D}|{direction}";
        byte[] bytes;
        try
        {
            bytes = protector.Unprotect(blob.Ciphertext, reference.KeyId, associatedData);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            try
            {
                bytes = protector.Unprotect(
                    blob.Ciphertext, reference.KeyId, legacyAssociatedData);
            }
            catch (Exception legacyException) when (legacyException is not OperationCanceledException)
            {
                throw new EvidenceReadException(
                    "Evidence content failed decryption or integrity verification.",
                    new AggregateException(exception, legacyException));
            }
        }

        var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!string.Equals(actual, reference.Sha256, StringComparison.Ordinal))
        {
            throw new EvidenceReadException("Evidence content hash does not match its record.");
        }

        string content;
        try
        {
            content = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new EvidenceReadException(
                "Evidence content is not valid UTF-8 text and cannot be quoted.",
                exception);
        }

        return new EvidenceContent(
            evidenceId,
            engagementId,
            direction,
            content,
            reference.Sha256,
            reference.Length,
            reference.Status,
            record.TargetHost,
            record.TargetPort,
            record.WorkerId,
            record.ToolName);
    }
}