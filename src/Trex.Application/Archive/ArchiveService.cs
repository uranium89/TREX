using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Application.Retention;
using Trex.Application.Security;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;

namespace Trex.Application.Archive;

/// <summary>
/// Archives completed engagements into encrypted, integrity-verified packages and restores
/// them as non-running drafts. The source record is never deleted by archiving. Tenant,
/// authorization, legal-hold, and retention rules apply.
/// </summary>
public sealed class ArchiveService
{
    public const int SchemaVersion = 1;

    private readonly IEngagementRepository _engagements;
    private readonly IFindingRepository _findings;
    private readonly IGraphRepository _graph;
    private readonly IEvidenceRepository _evidence;
    private readonly IEvidenceReader _evidenceReader;
    private readonly IRetentionStore _retention;
    private readonly IArchiveRecordRepository _records;
    private readonly IArchiveStore _store;
    private readonly IEnvelopeEncryptionService _encryption;
    private readonly IAuthorizationService _authorization;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public ArchiveService(
        IEngagementRepository engagements,
        IFindingRepository findings,
        IGraphRepository graph,
        IEvidenceRepository evidence,
        IEvidenceReader evidenceReader,
        IRetentionStore retention,
        IArchiveRecordRepository records,
        IArchiveStore store,
        IEnvelopeEncryptionService encryption,
        IAuthorizationService authorization,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _engagements = engagements ?? throw new ArgumentNullException(nameof(engagements));
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _evidenceReader = evidenceReader ?? throw new ArgumentNullException(nameof(evidenceReader));
        _retention = retention ?? throw new ArgumentNullException(nameof(retention));
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _encryption = encryption ?? throw new ArgumentNullException(nameof(encryption));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<EngagementArchive> ArchiveAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid engagementId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        var engagement = await _engagements.FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ArchiveBlockedException("Engagement does not exist.");
        if (engagement.State is not (EngagementState.Completed or EngagementState.Aborted))
        {
            throw new ArchiveBlockedException(
                "Only completed or aborted engagements can be archived.");
        }

        var holds = await _retention.ListHoldsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (holds.Any(hold => hold.IsActive && hold.Covers(engagementId)))
        {
            await AuditAsync(
                tenantId, user, "engagement.archive.blocked",
                $"Archive blocked by an active legal hold for engagement {engagementId:D}.",
                correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
            throw new ArchiveBlockedException("An active legal hold blocks archiving.");
        }

        var archiveId = Guid.NewGuid();
        try
        {
            var payload = await BuildPayloadAsync(
                tenantId, engagement, archiveId, cancellationToken).ConfigureAwait(false);
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(payload, ArchiveJson.Options);
            var envelope = await _encryption
                .EncryptAsync(plaintext, Aad(tenantId, engagementId, archiveId), cancellationToken)
                .ConfigureAwait(false);
            var ciphertext = JsonSerializer.SerializeToUtf8Bytes(envelope, ArchiveJson.Options);
            var storagePath = await _store
                .WriteAsync(tenantId, archiveId, ciphertext, cancellationToken)
                .ConfigureAwait(false);

            await VerifyStoredAsync(
                tenantId, engagementId, archiveId, storagePath, plaintext, cancellationToken)
                .ConfigureAwait(false);

            var now = _clock.UtcNow;
            var record = new EngagementArchive(
                archiveId,
                tenantId,
                engagementId,
                ArchiveStatus.Verified,
                storagePath,
                Convert.ToHexStringLower(SHA256.HashData(ciphertext)),
                now,
                now,
                null,
                null,
                null);
            await _records.AddAsync(record, cancellationToken).ConfigureAwait(false);
            await AuditAsync(
                tenantId, user, "engagement.archived",
                $"Engagement {engagementId:D} archived as {archiveId:D}; "
                + $"findings={payload.Findings.Count}, evidence={payload.Evidence.Count}.",
                correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
            return record;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await _records.AddAsync(
                new EngagementArchive(
                    archiveId, tenantId, engagementId, ArchiveStatus.Failed, string.Empty,
                    string.Empty, _clock.UtcNow, null, null, null,
                    "Archive creation or verification failed."),
                cancellationToken).ConfigureAwait(false);
            await AuditAsync(
                tenantId, user, "engagement.archive.failed",
                $"Archive {archiveId:D} failed: {exception.Message}",
                correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<ArchiveRestoreResult> RestoreAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid archiveId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        var record = await _records.FindAsync(tenantId, archiveId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ArchiveBlockedException("Archive does not exist.");
        if (record.Status == ArchiveStatus.Restored && record.RestoredEngagementId is { } existing)
        {
            return new ArchiveRestoreResult(archiveId, existing, AlreadyRestored: true);
        }

        if (record.Status != ArchiveStatus.Verified)
        {
            throw new ArchiveIntegrityException("Only a verified archive can be restored.");
        }

        var ciphertext = await _store
            .ReadAsync(tenantId, record.StoragePath, cancellationToken)
            .ConfigureAwait(false);
        var actual = Convert.ToHexStringLower(SHA256.HashData(ciphertext));
        if (!string.Equals(actual, record.CiphertextSha256, StringComparison.Ordinal))
        {
            throw new ArchiveIntegrityException("Archive ciphertext failed its SHA-256 check.");
        }

        byte[] plaintext;
        EngagementArchivePayload? payload;
        try
        {
            var envelope = JsonSerializer.Deserialize<EnvelopeCiphertext>(
                ciphertext, ArchiveJson.Options)
                ?? throw new ArchiveIntegrityException("Archive envelope is empty.");
            plaintext = await _encryption
                .DecryptAsync(
                    envelope,
                    Aad(tenantId, record.EngagementId, archiveId),
                    cancellationToken)
                .ConfigureAwait(false);
            payload = JsonSerializer.Deserialize<EngagementArchivePayload>(
                plaintext, ArchiveJson.Options);
        }
        catch (Exception exception) when (exception is JsonException or EnvelopeEncryptionException)
        {
            throw new ArchiveIntegrityException(
                "Archive content is corrupt or cannot be decrypted.", exception);
        }

        if (payload is null
            || payload.SchemaVersion != SchemaVersion
            || !string.Equals(payload.TenantId, tenantId, StringComparison.Ordinal)
            || payload.ArchiveId != archiveId)
        {
            throw new ArchiveIntegrityException("Archive manifest is invalid or cross-tenant.");
        }

        var now = _clock.UtcNow;
        var restored = Engagement.Create(
            tenantId,
            $"Restored: {payload.Name}",
            user.Subject,
            AuditActorCategory.Human,
            now,
            correlationId);
        await _engagements.AddAsync(restored, cancellationToken).ConfigureAwait(false);
        await _records.SaveAsync(
            record with
            {
                Status = ArchiveStatus.Restored,
                RestoredAtUtc = now,
                RestoredEngagementId = restored.Id
            },
            cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId, user, "engagement.restored",
            $"Archive {archiveId:D} restored as draft engagement {restored.Id:D}.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return new ArchiveRestoreResult(archiveId, restored.Id, AlreadyRestored: false);
    }

    public Task<IReadOnlyList<EngagementArchive>> ListAsync(
        AuthenticatedUser user,
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        return _records.ListAsync(tenantId, cancellationToken);
    }

    private async Task<EngagementArchivePayload> BuildPayloadAsync(
        string tenantId,
        Engagement engagement,
        Guid archiveId,
        CancellationToken cancellationToken)
    {
        var findings = await _findings
            .ListForEngagementAsync(tenantId, engagement.Id, cancellationToken)
            .ConfigureAwait(false);
        var evidence = await _evidence
            .ListForEngagementAsync(tenantId, engagement.Id, cancellationToken)
            .ConfigureAwait(false);
        var graph = await _graph.GetSnapshotAsync(tenantId, engagement.Id, cancellationToken)
            .ConfigureAwait(false);

        var findingItems = new List<ArchiveFindingItem>();
        var retests = new List<ArchiveRetestItem>();
        foreach (var finding in findings)
        {
            findingItems.Add(new ArchiveFindingItem(
                finding.Id,
                finding.Title,
                finding.Summary,
                finding.OriginalClaim,
                finding.Status.ToString(),
                finding.CvssScore,
                finding.CweId,
                finding.Evidence.Select(reference =>
                    $"evidence:{reference.EvidenceId:D}:{reference.Direction}").ToArray()));
            foreach (var retest in await _findings
                .ListRetestsAsync(tenantId, finding.Id, cancellationToken)
                .ConfigureAwait(false))
            {
                retests.Add(new ArchiveRetestItem(
                    retest.Id,
                    retest.FindingId,
                    retest.Result.ToString(),
                    retest.RetestedAtUtc,
                    retest.RoeReference,
                    retest.Method,
                    retest.ToolVersion));
            }
        }

        var evidenceItems = new List<ArchiveEvidenceItem>();
        var limitations = new List<string>();
        foreach (var record in evidence)
        {
            foreach (var direction in new[] { EvidenceDirection.Request, EvidenceDirection.Response })
            {
                var reference = direction == EvidenceDirection.Request
                    ? record.Request
                    : record.Response;
                if (reference is null)
                {
                    limitations.Add($"Evidence {record.Id:D} has no {direction} body.");
                    continue;
                }

                try
                {
                    var content = await _evidenceReader
                        .ReadAsync(tenantId, engagement.Id, record.Id, direction, cancellationToken)
                        .ConfigureAwait(false);
                    evidenceItems.Add(new ArchiveEvidenceItem(
                        record.Id,
                        direction.ToString(),
                        content.Sha256,
                        content.Length,
                        content.Status.ToString(),
                        reference.RedactionSummary,
                        content.Content));
                }
                catch (EvidenceReadException exception)
                {
                    limitations.Add(
                        $"Evidence {record.Id:D} {direction} unavailable: {exception.Message}");
                }
            }
        }

        return new EngagementArchivePayload(
            SchemaVersion,
            archiveId,
            tenantId,
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            _clock.UtcNow,
            JsonSerializer.SerializeToElement(graph, ArchiveJson.Options),
            findingItems,
            retests,
            evidenceItems,
            limitations);
    }

    private async Task VerifyStoredAsync(
        string tenantId,
        Guid engagementId,
        Guid archiveId,
        string storagePath,
        byte[] expectedPlaintext,
        CancellationToken cancellationToken)
    {
        var stored = await _store
            .ReadAsync(tenantId, storagePath, cancellationToken)
            .ConfigureAwait(false);
        var envelope = JsonSerializer.Deserialize<EnvelopeCiphertext>(stored, ArchiveJson.Options)
            ?? throw new ArchiveIntegrityException("Archive envelope is empty.");
        var decrypted = await _encryption
            .DecryptAsync(envelope, Aad(tenantId, engagementId, archiveId), cancellationToken)
            .ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(decrypted, expectedPlaintext))
        {
            throw new ArchiveIntegrityException("Archive read-back verification failed.");
        }
    }

    private void Authorize(AuthenticatedUser user, string tenantId)
    {
        ArgumentNullException.ThrowIfNull(user);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ManageEngagements);
        TenantGuard.Ensure(_tenant, tenantId);
    }

    private static string Aad(string tenantId, Guid engagementId, Guid archiveId) =>
        $"archive|{tenantId}|{engagementId:D}|{archiveId:D}";

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        AuthenticatedUser user,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = user.Subject,
                ActorCategory = AuditActorCategory.Human,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}