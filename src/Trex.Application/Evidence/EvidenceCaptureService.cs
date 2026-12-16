using System.Security.Cryptography;
using System.Text;

using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Evidence;

namespace Trex.Application.Evidence;

public sealed record RedactionResult(string Content, bool Redacted, string? Summary);

/// <summary>Redacts credentials and personal data before evidence is persisted.</summary>
public interface IEvidenceRedactor
{
    RedactionResult Redact(string content, string contentType);
}

public sealed record EvidenceProtectedContent(byte[] Ciphertext, string KeyId);

/// <summary>
/// Envelope encryption boundary. Implementations must use established platform
/// cryptography and fail closed when key material is unavailable.
/// </summary>
public interface IEvidenceProtector
{
    EvidenceProtectedContent Protect(ReadOnlySpan<byte> plaintext, string associatedData);

    byte[] Unprotect(
        ReadOnlySpan<byte> ciphertext,
        string keyId,
        string associatedData);
}

public sealed record EvidenceBlob(
    string Sha256,
    byte[] Ciphertext,
    string KeyId,
    long PlaintextLength,
    DateTimeOffset CreatedAtUtc);

public interface IEvidenceBlobStore
{
    Task AddAsync(string tenantId, EvidenceBlob blob, CancellationToken cancellationToken = default);

    Task<EvidenceBlob?> FindAsync(
        string tenantId,
        string sha256,
        CancellationToken cancellationToken = default);
}

public interface IEvidenceRepository
{
    Task AddAsync(EvidenceRecord record, CancellationToken cancellationToken = default);

    Task<EvidenceRecord?> FindAsync(
        string tenantId,
        Guid evidenceId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EvidenceRecord>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);
}

public sealed record EvidenceCaptureOptions
{
    public int MaxContentBytes { get; init; } = 256 * 1024;

    public EvidenceCaptureOptions Validate()
    {
        if (MaxContentBytes is < 1024 or > 8 * 1024 * 1024)
        {
            throw new InvalidOperationException(
                "Evidence MaxContentBytes must be between 1 KiB and 8 MiB.");
        }

        return this;
    }
}

public sealed record EvidenceCaptureInput(
    string TenantId,
    Guid EngagementId,
    string WorkerId,
    Guid ToolId,
    string ToolName,
    int ToolVersion,
    string ActionName,
    string CorrelationId,
    string TargetHost,
    int TargetPort,
    string RequestContent,
    string ResponseContent,
    string ContentType,
    bool IsError);

public sealed record EvidenceCaptureOutcome(
    Guid EvidenceId,
    string Reference,
    EvidenceCaptureStatus Status,
    bool Complete,
    bool Truncated,
    bool Redacted,
    string Summary);

public sealed class EvidenceCaptureException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Captures request/response bodies with redaction, size limits, SHA-256 content addressing,
/// encryption at rest, and explicit completeness metadata. Capture never silently claims a
/// complete or unredacted artifact.
/// </summary>
public sealed class EvidenceCaptureService
{
    private readonly IEvidenceRedactor _redactor;
    private readonly IEvidenceProtector _protector;
    private readonly IEvidenceBlobStore _blobs;
    private readonly IEvidenceRepository _repository;
    private readonly IClock _clock;
    private readonly EvidenceCaptureOptions _options;
    private readonly ITenantContext? _tenant;

    public EvidenceCaptureService(
        IEvidenceRedactor redactor,
        IEvidenceProtector protector,
        IEvidenceBlobStore blobs,
        IEvidenceRepository repository,
        IClock clock,
        EvidenceCaptureOptions? options = null,
        ITenantContext? tenant = null)
    {
        _redactor = redactor ?? throw new ArgumentNullException(nameof(redactor));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _blobs = blobs ?? throw new ArgumentNullException(nameof(blobs));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = (options ?? new EvidenceCaptureOptions()).Validate();
        _tenant = tenant;
    }

    public async Task<EvidenceCaptureOutcome> CaptureAsync(
        EvidenceCaptureInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        TenantGuard.Ensure(_tenant, input.TenantId);

        var evidenceId = Guid.NewGuid();
        var capturedAt = _clock.UtcNow;

        try
        {
            var request = CaptureContent(
                input,
                evidenceId,
                EvidenceDirection.Request,
                input.RequestContent,
                cancellationToken);
            var response = CaptureContent(
                input,
                evidenceId,
                EvidenceDirection.Response,
                input.ResponseContent,
                cancellationToken);

            await _blobs.AddAsync(input.TenantId, request.Blob, cancellationToken)
                .ConfigureAwait(false);
            await _blobs.AddAsync(input.TenantId, response.Blob, cancellationToken)
                .ConfigureAwait(false);

            var status = Aggregate(request.Reference.Status, response.Reference.Status);
            var record = EvidenceRecord.Create(
                evidenceId,
                input.TenantId,
                input.EngagementId,
                input.WorkerId,
                input.ToolId,
                input.ToolName,
                input.ToolVersion,
                input.ActionName,
                input.CorrelationId,
                input.TargetHost,
                input.TargetPort,
                status,
                failureReason: null,
                request.Reference,
                response.Reference,
                labels: input.IsError ? ["tool-error"] : null,
                capturedAt);

            await _repository.AddAsync(record, cancellationToken).ConfigureAwait(false);

            var truncated = status == EvidenceCaptureStatus.Truncated;
            var redacted = request.Reference.Status == EvidenceCaptureStatus.Redacted
                || response.Reference.Status == EvidenceCaptureStatus.Redacted;
            return new EvidenceCaptureOutcome(
                evidenceId,
                $"evidence:{evidenceId:D}",
                status,
                status == EvidenceCaptureStatus.Complete,
                truncated,
                redacted,
                Describe(status, request.Reference, response.Reference));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (EvidenceCaptureException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return await RecordFailureAsync(input, evidenceId, capturedAt, exception, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<EvidenceCaptureOutcome> RecordFailureAsync(
        EvidenceCaptureInput input,
        Guid evidenceId,
        DateTimeOffset capturedAt,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var record = EvidenceRecord.Create(
            evidenceId,
            input.TenantId,
            input.EngagementId,
            input.WorkerId,
            input.ToolId,
            input.ToolName,
            input.ToolVersion,
            input.ActionName,
            input.CorrelationId,
            input.TargetHost,
            input.TargetPort,
            EvidenceCaptureStatus.Failed,
            failureReason: "Evidence content protection or storage failed.",
            request: null,
            response: null,
            labels: ["capture-failed"],
            capturedAt);

        try
        {
            await _repository.AddAsync(record, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception persistenceException) when (persistenceException is not OperationCanceledException)
        {
            throw new EvidenceCaptureException(
                "Evidence capture and its failure record could not be persisted.",
                new AggregateException(exception, persistenceException));
        }

        return new EvidenceCaptureOutcome(
            evidenceId,
            $"evidence:{evidenceId:D}",
            EvidenceCaptureStatus.Failed,
            Complete: false,
            Truncated: false,
            Redacted: false,
            "Evidence capture failed; no content was stored. The failure is recorded.");
    }

    private CapturedContent CaptureContent(
        EvidenceCaptureInput input,
        Guid evidenceId,
        EvidenceDirection direction,
        string content,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var redaction = _redactor.Redact(content ?? string.Empty, input.ContentType);
        var (limited, truncated) = Limit(redaction.Content, _options.MaxContentBytes);
        var bytes = Encoding.UTF8.GetBytes(limited);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        // Bind the shared, content-addressed blob to its tenant and hash only: the same
        // content is stored once per tenant and read by many evidence items. Per-evidence
        // binding stays in the evidence row that references this hash.
        var associatedData = $"{input.TenantId}|{sha256}";
        var protectedContent = _protector.Protect(bytes, associatedData);

        var status = truncated
            ? EvidenceCaptureStatus.Truncated
            : redaction.Redacted
                ? EvidenceCaptureStatus.Redacted
                : EvidenceCaptureStatus.Complete;

        var reference = EvidenceContentReference.Create(
            input.ContentType,
            sha256,
            bytes.Length,
            protectedContent.KeyId,
            status,
            redaction.Summary);

        var blob = new EvidenceBlob(
            sha256,
            protectedContent.Ciphertext,
            protectedContent.KeyId,
            bytes.Length,
            _clock.UtcNow);

        return new CapturedContent(reference, blob, truncated);
    }

    private static (string Content, bool Truncated) Limit(string content, int maxBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        if (bytes.Length <= maxBytes)
        {
            return (content, false);
        }

        var length = maxBytes;
        while (length > 0 && (bytes[length] & 0b1100_0000) == 0b1000_0000)
        {
            length--;
        }

        var truncated = Encoding.UTF8.GetString(bytes, 0, length);
        return (truncated + "\n[TRUNCATED]", true);
    }

    private static EvidenceCaptureStatus Aggregate(
        EvidenceCaptureStatus request,
        EvidenceCaptureStatus response)
    {
        if (request == EvidenceCaptureStatus.Failed || response == EvidenceCaptureStatus.Failed)
        {
            return EvidenceCaptureStatus.Failed;
        }

        if (request == EvidenceCaptureStatus.Truncated || response == EvidenceCaptureStatus.Truncated)
        {
            return EvidenceCaptureStatus.Truncated;
        }

        if (request == EvidenceCaptureStatus.Redacted || response == EvidenceCaptureStatus.Redacted)
        {
            return EvidenceCaptureStatus.Redacted;
        }

        return EvidenceCaptureStatus.Complete;
    }

    private static string Describe(
        EvidenceCaptureStatus status,
        EvidenceContentReference request,
        EvidenceContentReference response) =>
        status switch
        {
            EvidenceCaptureStatus.Complete => "Evidence captured completely.",
            EvidenceCaptureStatus.Redacted =>
                "Evidence captured with sensitive values redacted.",
            EvidenceCaptureStatus.Truncated =>
                $"Evidence captured but truncated at the size limit (request={request.Length}, response={response.Length} bytes).",
            _ => $"Evidence capture status is {status}."
        };

    private sealed record CapturedContent(
        EvidenceContentReference Reference,
        EvidenceBlob Blob,
        bool Truncated);
}