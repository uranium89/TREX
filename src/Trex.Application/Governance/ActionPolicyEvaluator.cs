using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Governance;

/// <summary>
/// Applies the engagement's action policy to trusted action metadata after checking the
/// approved RoE and target scope. Unknown classes, missing policy, missing authorization,
/// out-of-scope targets, and invalid approvals all fail closed. Destructive actions always
/// require individual human approval even when the policy says AutoAllow.
/// </summary>
public sealed class ActionPolicyEvaluator
{
    private readonly IActionPolicyRepository _policyRepository;
    private readonly IRoeRepository _roeRepository;
    private readonly IApprovalRepository _approvalRepository;
    private readonly ScopeEvaluator _scopeEvaluator;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public ActionPolicyEvaluator(
        IActionPolicyRepository policyRepository,
        IRoeRepository roeRepository,
        IApprovalRepository approvalRepository,
        ScopeEvaluator scopeEvaluator,
        AuditService audit,
        IClock clock)
    {
        _policyRepository = policyRepository ?? throw new ArgumentNullException(nameof(policyRepository));
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _approvalRepository = approvalRepository ?? throw new ArgumentNullException(nameof(approvalRepository));
        _scopeEvaluator = scopeEvaluator ?? throw new ArgumentNullException(nameof(scopeEvaluator));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<ActionPolicyDecision> EvaluateAsync(
        string tenantId,
        Guid engagementId,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        ActorContext actor,
        string correlationId,
        Guid? approvalId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var now = _clock.UtcNow;

        TrustedAction action;
        try
        {
            action = TrustedAction.Create(actionName, actionClass);
        }
        catch (ArgumentException exception)
        {
            return await RecordAsync(
                Deny(
                    $"Invalid trusted action metadata: {exception.Message}",
                    actionName,
                    actionClass,
                    targetHost,
                    targetPort,
                    0,
                    null),
                tenantId,
                engagementId,
                actionName,
                actionClass,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var policy = await _policyRepository
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        if (policy is null)
        {
            return await RecordAsync(
                Deny(
                    "No action policy is configured for this engagement.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    0,
                    null),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var roe = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        if (roe is null)
        {
            return await RecordAsync(
                Deny(
                    "No approved Rules of Engagement is current for this engagement.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    null),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        if (!roe.IsValidAt(now))
        {
            return await RecordAsync(
                Deny(
                    $"Approved Rules of Engagement '{roe.AuthorizationReference}' is not valid at {now:O}.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    null),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        if (!roe.PermittedActionClasses.Contains(action.Class))
        {
            return await RecordAsync(
                Deny(
                    $"Action class '{action.Class}' is not permitted by Rules of Engagement "
                    + $"'{roe.AuthorizationReference}'.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    null),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var scope = await _scopeEvaluator
            .EvaluateAsync(
                tenantId,
                engagementId,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken)
            .ConfigureAwait(false);

        if (!scope.IsAllowed)
        {
            return await RecordAsync(
                Deny(
                    $"Target scope denied: {scope.Reason}",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    scope),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var mode = policy.ModeFor(action.Class);
        if (action.Class == ActionClass.Destructive && mode == ApprovalMode.AutoAllow)
        {
            mode = ApprovalMode.RequireApproval;
        }

        switch (mode)
        {
            case ApprovalMode.Forbid:
                return await RecordAsync(
                    Deny(
                        $"Action class '{action.Class}' is forbidden by policy v{policy.Version}.",
                        action.Name,
                        action.Class,
                        targetHost,
                        targetPort,
                        policy.Version,
                        scope),
                    tenantId,
                    engagementId,
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);

            case ApprovalMode.AutoAllow:
                return await RecordAsync(
                    Allow(
                        $"Action class '{action.Class}' is auto-allowed by policy v{policy.Version}.",
                        action.Name,
                        action.Class,
                        targetHost,
                        targetPort,
                        policy.Version,
                        scope),
                    tenantId,
                    engagementId,
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);

            case ApprovalMode.RequireApproval:
                return await EvaluateApprovalAsync(
                    tenantId,
                    engagementId,
                    action,
                    targetHost,
                    targetPort,
                    policy,
                    scope,
                    approvalId,
                    now,
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);

            default:
                return await RecordAsync(
                    Deny(
                        "Unknown approval mode; failing closed.",
                        action.Name,
                        action.Class,
                        targetHost,
                        targetPort,
                        policy.Version,
                        scope),
                    tenantId,
                    engagementId,
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ActionPolicyDecision> EvaluateApprovalAsync(
        string tenantId,
        Guid engagementId,
        TrustedAction action,
        string targetHost,
        int targetPort,
        ActionPolicy policy,
        ScopeDecision scope,
        Guid? approvalId,
        DateTimeOffset now,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (approvalId is null)
        {
            return await RecordAsync(
                RequireApproval(
                    $"Action class '{action.Class}' requires individual human approval.",
                    action,
                    targetHost,
                    targetPort,
                    policy.Version,
                    scope),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var approval = await _approvalRepository
            .FindAsync(tenantId, approvalId.Value, cancellationToken)
            .ConfigureAwait(false);

        if (approval is null
            || approval.EngagementId != engagementId
            || !approval.Matches(action.Name, action.Class, targetHost, targetPort))
        {
            return await RecordAsync(
                Deny(
                    "Approval does not match this action, target, and engagement.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    scope),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        if (!approval.IsUsableAt(now))
        {
            return await RecordAsync(
                Deny(
                    $"Approval '{approval.Id}' is {approval.Status} or expired.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    scope),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var expectedRevision = approval.Revision;
        try
        {
            approval.Consume(now);
            await _approvalRepository
                .SaveAsync(approval, expectedRevision, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ApprovalConcurrencyException)
        {
            return await RecordAsync(
                Deny(
                    $"Approval '{approval.Id}' was already used or modified concurrently.",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    scope),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidApprovalStateException exception)
        {
            return await RecordAsync(
                Deny(
                    $"Approval '{approval.Id}' is not usable: {exception.Message}",
                    action.Name,
                    action.Class,
                    targetHost,
                    targetPort,
                    policy.Version,
                    scope),
                tenantId,
                engagementId,
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        return await RecordAsync(
            Allow(
                $"Action individually approved by '{approval.DecidedBy}'.",
                action.Name,
                action.Class,
                targetHost,
                targetPort,
                policy.Version,
                scope,
                approval.Id),
            tenantId,
            engagementId,
            action.Name,
            action.Class,
            targetHost,
            targetPort,
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<ActionPolicyDecision> RecordAsync(
        ActionPolicyDecision decision,
        string tenantId,
        Guid engagementId,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "action.policy.evaluated",
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = decision.Outcome switch
                {
                    ActionPolicyOutcome.Allow => AuditOutcome.Allowed,
                    ActionPolicyOutcome.RequireApproval => AuditOutcome.ApprovalRequired,
                    _ => AuditOutcome.Denied
                },
                Reason = $"{actionClass} action '{actionName}' on {targetHost}:{targetPort} "
                    + $"-> {decision.Outcome}. {decision.Reason}"
            },
            cancellationToken).ConfigureAwait(false);

        return decision;
    }

    private static ActionPolicyDecision Deny(
        string reason,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        int policyVersion,
        ScopeDecision? scope) =>
        ActionPolicyDecision.Create(
            ActionPolicyOutcome.Deny,
            reason,
            actionName,
            actionClass,
            targetHost,
            targetPort,
            policyVersion,
            scope);

    private static ActionPolicyDecision Allow(
        string reason,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        int policyVersion,
        ScopeDecision scope,
        Guid? approvalId = null) =>
        ActionPolicyDecision.Create(
            ActionPolicyOutcome.Allow,
            reason,
            actionName,
            actionClass,
            targetHost,
            targetPort,
            policyVersion,
            scope,
            approvalId);

    private static ActionPolicyDecision RequireApproval(
        string reason,
        TrustedAction action,
        string targetHost,
        int targetPort,
        int policyVersion,
        ScopeDecision scope) =>
        ActionPolicyDecision.Create(
            ActionPolicyOutcome.RequireApproval,
            reason,
            action.Name,
            action.Class,
            targetHost,
            targetPort,
            policyVersion,
            scope);
}