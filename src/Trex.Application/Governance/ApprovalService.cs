using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Creates and decides individual action approvals. Self-approval is rejected.</summary>
public sealed class ApprovalService
{
    private static readonly TimeSpan MaxApprovalLifetime = TimeSpan.FromHours(24);

    private readonly IApprovalRepository _repository;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public ApprovalService(
        IApprovalRepository repository,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public Task<IReadOnlyList<ApprovalRequest>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.ListForEngagementAsync(tenantId, engagementId, cancellationToken);

    public async Task<ApprovalRequest> CreateAsync(
        string tenantId,
        Guid engagementId,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        string reason,
        ActorContext requestedBy,
        DateTimeOffset expiresAtUtc,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestedBy);
        if (requestedBy.Category != AuditActorCategory.Human)
        {
            throw new ArgumentException("Only a human actor may request an approval.", nameof(requestedBy));
        }

        var now = _clock.UtcNow;
        if (expiresAtUtc.ToUniversalTime() > now.Add(MaxApprovalLifetime))
        {
            throw new ArgumentException(
                $"Approval expiry cannot be more than {MaxApprovalLifetime.TotalHours} hours away.",
                nameof(expiresAtUtc));
        }

        var approval = ApprovalRequest.Create(
            tenantId,
            engagementId,
            actionName,
            actionClass,
            targetHost,
            targetPort,
            requestedBy.Id,
            reason,
            now,
            expiresAtUtc);

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = requestedBy.Id,
                ActorCategory = requestedBy.Category,
                Action = "approval.requested",
                OccurredAtUtc = now,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.ApprovalRequired,
                Reason = $"{actionClass} action '{approval.ActionName}' on "
                    + $"{approval.TargetHost}:{approval.TargetPort} requires approval. {approval.RequestReason}"
            },
            cancellationToken).ConfigureAwait(false);

        await _repository.AddAsync(approval, cancellationToken).ConfigureAwait(false);
        return approval;
    }

    public async Task<ApprovalRequest> ApproveAsync(
        string tenantId,
        Guid approvalId,
        ActorContext approver,
        string? reason,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approver);

        var approval = await LoadAsync(tenantId, approvalId, cancellationToken).ConfigureAwait(false);
        var expectedRevision = approval.Revision;
        approval.Approve(approver.Id, approver.Category, _clock.UtcNow, reason);

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = approval.EngagementId.ToString("D"),
                ActorId = approver.Id,
                ActorCategory = approver.Category,
                Action = "approval.approved",
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = $"Approved {approval.ActionClass} action '{approval.ActionName}' on "
                    + $"{approval.TargetHost}:{approval.TargetPort}."
            },
            cancellationToken).ConfigureAwait(false);

        await _repository
            .SaveAsync(approval, expectedRevision, cancellationToken)
            .ConfigureAwait(false);
        return approval;
    }

    public async Task<ApprovalRequest> DenyAsync(
        string tenantId,
        Guid approvalId,
        ActorContext decider,
        string? reason,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decider);

        var approval = await LoadAsync(tenantId, approvalId, cancellationToken).ConfigureAwait(false);
        var expectedRevision = approval.Revision;
        approval.Deny(decider.Id, decider.Category, _clock.UtcNow, reason);

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = approval.EngagementId.ToString("D"),
                ActorId = decider.Id,
                ActorCategory = decider.Category,
                Action = "approval.denied",
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Denied,
                Reason = $"Denied {approval.ActionClass} action '{approval.ActionName}' on "
                    + $"{approval.TargetHost}:{approval.TargetPort}."
            },
            cancellationToken).ConfigureAwait(false);

        await _repository
            .SaveAsync(approval, expectedRevision, cancellationToken)
            .ConfigureAwait(false);
        return approval;
    }

    public Task<ApprovalRequest?> FindAsync(
        string tenantId,
        Guid approvalId,
        CancellationToken cancellationToken = default) =>
        _repository.FindAsync(tenantId, approvalId, cancellationToken);

    public Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.ListPendingAsync(tenantId, engagementId, cancellationToken);

    private async Task<ApprovalRequest> LoadAsync(
        string tenantId,
        Guid approvalId,
        CancellationToken cancellationToken)
    {
        return await _repository
            .FindAsync(tenantId, approvalId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Approval '{approvalId}' was not found.");
    }
}