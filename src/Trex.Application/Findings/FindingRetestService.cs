
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Governance;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Domain.Governance;

namespace Trex.Application.Findings;

public sealed record FindingRetestRequest(
    FindingRetestResult Result,
    string Method,
    int ToolVersion,
    ActionClass ActionClass,
    Guid? EvidenceId = null,
    EvidenceDirection EvidenceDirection = EvidenceDirection.Response,
    string? Quote = null,
    string? Notes = null,
    Guid? ApprovalId = null);

public sealed class RetestAuthorizationException(string message) : Exception(message);

/// <summary>
/// Runs a finding retest under current authorization, scope, and action policy. Results are
/// appended; the original finding, evidence, and claim are never mutated. Only verified
/// findings can be retested.
/// </summary>
public sealed class FindingRetestService
{
    private readonly IFindingRepository _repository;
    private readonly IEvidenceReader _evidence;
    private readonly IRoeRepository _roeRepository;
    private readonly ActionPolicyEvaluator _policy;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public FindingRetestService(
        IFindingRepository repository,
        IEvidenceReader evidence,
        IRoeRepository roeRepository,
        ActionPolicyEvaluator policy,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<FindingRetest> RetestAsync(
        string tenantId,
        Guid findingId,
        FindingRetestRequest request,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();
        TenantGuard.Ensure(_tenant, tenantId);

        var finding = await _repository.FindAsync(tenantId, findingId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new RetestAuthorizationException("Finding does not exist.");
        try
        {
            if (finding.Status != FindingStatus.Verified)
            {
                throw new RetestAuthorizationException(
                    "Only a verified finding can be retested.");
            }

            var now = _clock.UtcNow;
            var roe = await _roeRepository
                .FindCurrentApprovedAsync(tenantId, finding.EngagementId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new RetestAuthorizationException(
                    "A current approved Rules of Engagement is required.");
            if (!roe.IsValidAt(now))
            {
                throw new RetestAuthorizationException(
                    $"Rules of Engagement '{roe.AuthorizationReference}' is not valid at {now:O}.");
            }

            var decision = await _policy
                .EvaluateAsync(
                    tenantId,
                    finding.EngagementId,
                    "finding.retest",
                    request.ActionClass,
                    finding.AffectedHost,
                    finding.AffectedPort,
                    actor,
                    correlationId,
                    request.ApprovalId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!decision.IsAllowed)
            {
                throw new RetestAuthorizationException(
                    $"Retest is not authorized: {decision.Reason}");
            }

            var evidence = await VerifyEvidenceAsync(
                tenantId,
                finding,
                request,
                cancellationToken).ConfigureAwait(false);

            var retest = FindingRetest.Create(
                Guid.NewGuid(),
                tenantId,
                finding.Id,
                request.Result,
                now,
                roe.AuthorizationReference,
                request.Method,
                request.ToolVersion,
                actor.Id,
                request.Notes,
                evidence);

            await _repository.AddRetestAsync(retest, cancellationToken).ConfigureAwait(false);
            await _repository.AddTransitionAsync(
                finding.Transition(
                    FindingTransitionKind.Retest,
                    FindingStatus.Verified,
                    actor.Id,
                    now,
                    reason: $"Retest result {retest.Result}.",
                    evidenceReference: evidence is null ? null : $"evidence:{evidence.EvidenceId:D}",
                    detail: $"{retest.Method} v{retest.ToolVersion}; roe={retest.RoeReference}"),
                cancellationToken).ConfigureAwait(false);
            await AuditAsync(
                finding,
                actor,
                "finding.retest.completed",
                $"Retest recorded {retest.Result} using {retest.Method} v{retest.ToolVersion}; "
                + $"roe={retest.RoeReference}; evidence={retest.Evidence?.EvidenceId.ToString("D") ?? "none"}.",
                correlationId,
                AuditOutcome.Allowed,
                cancellationToken).ConfigureAwait(false);
            return retest;
        }
        catch (Exception exception) when (
            exception is RetestAuthorizationException
                or FindingVerificationException
                or EvidenceReadException)
        {
            await AuditAsync(
                finding,
                actor,
                "finding.retest.denied",
                $"Retest denied: {exception.Message}",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<FindingEvidenceReference?> VerifyEvidenceAsync(
        string tenantId,
        Finding finding,
        FindingRetestRequest request,
        CancellationToken cancellationToken)
    {
        if (request.EvidenceId is null)
        {
            if (request.Result != FindingRetestResult.CannotConfirm)
            {
                throw new FindingVerificationException(
                    "StillReproducible and Fixed retests require new evidence and an exact quote.");
            }

            return null;
        }

        if (string.IsNullOrWhiteSpace(request.Quote))
        {
            throw new FindingVerificationException(
                "A retest evidence quote is required when evidence is supplied.");
        }

        var content = await _evidence
            .ReadAsync(
                tenantId,
                finding.EngagementId,
                request.EvidenceId.Value,
                request.EvidenceDirection,
                cancellationToken)
            .ConfigureAwait(false);
        if (!content.Content.Contains(request.Quote, StringComparison.Ordinal))
        {
            throw new FindingVerificationException(
                "The retest quote was not found in the integrity-checked evidence content.");
        }

        return FindingEvidenceReference.Create(
            content.EvidenceId,
            content.Direction,
            content.Sha256,
            request.Quote);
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
}