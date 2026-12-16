using System.Security.Cryptography;
using System.Text;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;

namespace Trex.Application.Findings;

public sealed record FindingDraft(
    string TenantId,
    Guid EngagementId,
    string Title,
    string Summary,
    string CvssV4Vector,
    decimal CvssScore,
    string? CweId,
    string AffectedHost,
    int AffectedPort,
    FindingSourceKind SourceKind,
    string SourceReference);

public interface IFindingRepository
{
    Task AddAsync(Finding finding, CancellationToken cancellationToken = default);

    Task<Finding?> FindAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(
        Finding finding,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task AddTransitionAsync(
        FindingTransition transition,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Finding>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default);

    Task AddRetestAsync(
        FindingRetest retest,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Finding lifecycle service. Verification reads evidence through the integrity-checked
/// reader, requires an exact quote match, requires human severity review, and appends
/// transitions/audit records instead of rewriting the original claim.
/// </summary>
public sealed class FindingService
{
    private readonly IFindingRepository _repository;
    private readonly IEvidenceReader _evidence;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public FindingService(
        IFindingRepository repository,
        IEvidenceReader evidence,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<Finding> CreateAsync(
        FindingDraft draft,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, draft.TenantId);

        var now = _clock.UtcNow;
        var finding = Finding.Create(
            Guid.NewGuid(),
            draft.TenantId,
            draft.EngagementId,
            draft.Title,
            draft.Summary,
            draft.CvssV4Vector,
            draft.CvssScore,
            draft.CweId,
            draft.AffectedHost,
            draft.AffectedPort,
            draft.SourceKind,
            draft.SourceReference,
            actor.Id,
            now);

        await _repository.AddAsync(finding, cancellationToken).ConfigureAwait(false);
        await _repository.AddTransitionAsync(
            finding.Transition(
                FindingTransitionKind.Created,
                FindingStatus.Proposed,
                actor.Id,
                now,
                reason: "Finding proposed.",
                detail: finding.SourceKind.ToString()),
            cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            finding,
            actor,
            "finding.created",
            $"Finding '{finding.Title}' created with source {finding.SourceKind}.",
            correlationId,
            AuditOutcome.Recorded,
            cancellationToken).ConfigureAwait(false);
        return finding;
    }

    public async Task<Finding> ReviewSeverityAsync(
        string tenantId,
        Guid findingId,
        string cvssV4Vector,
        decimal cvssScore,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Category != AuditActorCategory.Human)
        {
            throw new AuthorizationDeniedException(
                "Severity review requires a human reviewer.");
        }

        var finding = await LoadAsync(tenantId, findingId, cancellationToken).ConfigureAwait(false);
        var expectedRevision = finding.Revision;
        var now = _clock.UtcNow;
        finding.ReviewSeverity(cvssV4Vector, cvssScore, actor.Id, now);
        await _repository.SaveAsync(finding, expectedRevision, cancellationToken).ConfigureAwait(false);
        await _repository.AddTransitionAsync(
            finding.Transition(
                FindingTransitionKind.SeverityReviewed,
                FindingStatus.Proposed,
                actor.Id,
                now,
                reason: "Human severity review recorded.",
                detail: $"CVSS v4 score {cvssScore}."),
            cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            finding,
            actor,
            "finding.severity.reviewed",
            $"Finding severity reviewed as CVSS v4 {cvssScore}.",
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);
        return finding;
    }

    public async Task<Finding> VerifyAsync(
        string tenantId,
        Guid findingId,
        Guid evidenceId,
        EvidenceDirection direction,
        string quote,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(quote);
        var trimmedQuote = quote.Trim();

        var finding = await LoadAsync(tenantId, findingId, cancellationToken).ConfigureAwait(false);
        try
        {
            if (direction != EvidenceDirection.Response)
            {
                throw new FindingVerificationException(
                    "Only response-side evidence can verify a finding; request content is caller-controlled.");
            }

            EnsureMeaningfulQuote(trimmedQuote);

            var content = await _evidence
                .ReadAsync(
                    tenantId,
                    finding.EngagementId,
                    evidenceId,
                    direction,
                    cancellationToken)
                .ConfigureAwait(false);

            if (string.Equals(content.WorkerId, "traffic-inspector", StringComparison.OrdinalIgnoreCase)
                || string.Equals(content.ToolName, "traffic.link", StringComparison.OrdinalIgnoreCase))
            {
                throw new FindingVerificationException(
                    "Evidence captured from manually ingested traffic cannot verify a finding.");
            }

            if (content.TargetHost is { } capturedHost
                && !string.Equals(
                    capturedHost.Trim(), finding.AffectedHost.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new FindingVerificationException(
                    "The evidence was captured for a different host than the finding.");
            }

            if (content.TargetPort is { } capturedPort && capturedPort != finding.AffectedPort)
            {
                throw new FindingVerificationException(
                    "The evidence was captured for a different port than the finding.");
            }

            if (!content.Content.Contains(trimmedQuote, StringComparison.Ordinal))
            {
                throw new FindingVerificationException(
                    "The exact quote was not found in the integrity-checked evidence content.");
            }

            var expectedRevision = finding.Revision;
            var now = _clock.UtcNow;
            finding.Verify(
                new FindingEvidenceProof(
                    evidenceId,
                    direction,
                    content.Sha256,
                    trimmedQuote,
                    now),
                actor.Id,
                now);

            await _repository.SaveAsync(finding, expectedRevision, cancellationToken)
                .ConfigureAwait(false);
            await _repository.AddTransitionAsync(
                finding.Transition(
                    FindingTransitionKind.Verified,
                    FindingStatus.Proposed,
                    actor.Id,
                    now,
                    reason: "Exact quote matched stored evidence.",
                    evidenceReference: $"evidence:{evidenceId:D}",
                    detail: $"contentSha256={content.Sha256}; quoteSha256={Hash(quote)}"),
                cancellationToken).ConfigureAwait(false);
            await AuditAsync(
                finding,
                actor,
                "finding.verified",
                $"Finding verified against evidence {evidenceId:D} ({direction}); "
                + $"contentSha256={content.Sha256}; quoteSha256={Hash(quote)}.",
                correlationId,
                AuditOutcome.Allowed,
                cancellationToken).ConfigureAwait(false);
            return finding;
        }
        catch (Exception exception) when (
            exception is FindingVerificationException or EvidenceReadException)
        {
            await AuditAsync(
                finding,
                actor,
                "finding.verification.denied",
                $"Finding verification failed: {exception.Message}",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private static void EnsureMeaningfulQuote(string quote)
    {
        if (quote.Length < FindingEvidenceReference.MinimumQuoteLength)
        {
            throw new FindingVerificationException(
                $"A quote of at least {FindingEvidenceReference.MinimumQuoteLength} characters is required.");
        }

        if (quote.Contains("[REDACTED]", StringComparison.OrdinalIgnoreCase)
            || quote.Contains("[TRUNCATED]", StringComparison.OrdinalIgnoreCase))
        {
            throw new FindingVerificationException(
                "A quote cannot include redaction or truncation markers.");
        }

        var token = quote.Trim();
        if (token.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)
            || token.Equals("content-type: text/html", StringComparison.OrdinalIgnoreCase))
        {
            throw new FindingVerificationException(
                "A protocol token is not meaningful evidence.");
        }
    }

    public Task<Finding?> GetAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default) =>
        _repository.FindAsync(tenantId, findingId, cancellationToken);

    public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.ListForEngagementAsync(tenantId, engagementId, cancellationToken);

    public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default) =>
        _repository.ListTransitionsAsync(tenantId, findingId, cancellationToken);

    public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default) =>
        _repository.ListRetestsAsync(tenantId, findingId, cancellationToken);

    private async Task<Finding> LoadAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken)
    {
        TenantGuard.Ensure(_tenant, tenantId);
        return await _repository.FindAsync(tenantId, findingId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new FindingVerificationException("Finding does not exist.");
    }

    private Task<AuditEntry> AuditAsync(
        Finding finding,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = finding.TenantId,
                EngagementId = finding.EngagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}