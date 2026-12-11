using Trex.Domain.Audit;
using Trex.Domain.Scope;

namespace Trex.Domain.Governance;

/// <summary>
/// One individual human approval for one proposed action and target. Approval is single-use:
/// consuming it before dispatch prevents replay and approval races.
/// </summary>
public sealed class ApprovalRequest
{
    private const int MaxActorIdLength = 200;
    private const int MaxActionNameLength = 200;
    private const int MaxReasonLength = 1000;

    private ApprovalRequest(
        string tenantId,
        Guid id,
        Guid engagementId,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        string requestedBy,
        string requestReason,
        DateTimeOffset requestedAtUtc,
        DateTimeOffset expiresAtUtc,
        ApprovalStatus status,
        string? decidedBy,
        DateTimeOffset? decidedAtUtc,
        string? decisionReason,
        DateTimeOffset? consumedAtUtc,
        long revision)
    {
        TenantId = tenantId;
        Id = id;
        EngagementId = engagementId;
        ActionName = actionName;
        ActionClass = actionClass;
        TargetHost = targetHost;
        TargetPort = targetPort;
        RequestedBy = requestedBy;
        RequestReason = requestReason;
        RequestedAtUtc = requestedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        Status = status;
        DecidedBy = decidedBy;
        DecidedAtUtc = decidedAtUtc;
        DecisionReason = decisionReason;
        ConsumedAtUtc = consumedAtUtc;
        Revision = revision;
    }

    public string TenantId { get; }

    public Guid Id { get; }

    public Guid EngagementId { get; }

    public string ActionName { get; }

    public ActionClass ActionClass { get; }

    public string TargetHost { get; }

    public int TargetPort { get; }

    public string RequestedBy { get; }

    public string RequestReason { get; }

    public DateTimeOffset RequestedAtUtc { get; }

    public DateTimeOffset ExpiresAtUtc { get; }

    public ApprovalStatus Status { get; private set; }

    public string? DecidedBy { get; private set; }

    public DateTimeOffset? DecidedAtUtc { get; private set; }

    public string? DecisionReason { get; private set; }

    public DateTimeOffset? ConsumedAtUtc { get; private set; }

    public long Revision { get; private set; }

    public static ApprovalRequest Create(
        string tenantId,
        Guid engagementId,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        string requestedBy,
        string reason,
        DateTimeOffset requestedAtUtc,
        DateTimeOffset expiresAtUtc,
        Guid? id = null)
    {
        ValidateActor(tenantId, nameof(tenantId), 64);
        ValidateActor(requestedBy, nameof(requestedBy), MaxActorIdLength);
        ValidateActionName(actionName);
        ValidateReason(reason, nameof(reason));
        if (!Enum.IsDefined(actionClass))
        {
            throw new ArgumentException("Unknown action class.", nameof(actionClass));
        }

        var target = ScopeTarget.Create(targetHost, targetPort);
        var requestedAt = requestedAtUtc.ToUniversalTime();
        var expiresAt = expiresAtUtc.ToUniversalTime();
        if (expiresAt <= requestedAt)
        {
            throw new ArgumentException("Approval expiry must be after the request time.", nameof(expiresAtUtc));
        }

        return new ApprovalRequest(
            tenantId.Trim(),
            id ?? Guid.NewGuid(),
            engagementId,
            actionName.Trim(),
            actionClass,
            target.Host,
            target.Port,
            requestedBy.Trim(),
            reason.Trim(),
            requestedAt,
            expiresAt,
            ApprovalStatus.Pending,
            null,
            null,
            null,
            null,
            0);
    }

    public static ApprovalRequest Rehydrate(
        string tenantId,
        Guid id,
        Guid engagementId,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        string requestedBy,
        string requestReason,
        DateTimeOffset requestedAtUtc,
        DateTimeOffset expiresAtUtc,
        ApprovalStatus status,
        string? decidedBy,
        DateTimeOffset? decidedAtUtc,
        string? decisionReason,
        DateTimeOffset? consumedAtUtc,
        long revision) =>
        new(
            tenantId,
            id,
            engagementId,
            actionName,
            actionClass,
            targetHost,
            targetPort,
            requestedBy,
            requestReason,
            requestedAtUtc.ToUniversalTime(),
            expiresAtUtc.ToUniversalTime(),
            status,
            decidedBy,
            decidedAtUtc?.ToUniversalTime(),
            decisionReason,
            consumedAtUtc?.ToUniversalTime(),
            revision);

    public bool IsUsableAt(DateTimeOffset instant) =>
        Status == ApprovalStatus.Approved && instant.ToUniversalTime() <= ExpiresAtUtc;

    public bool Matches(string actionName, ActionClass actionClass, string targetHost, int targetPort)
    {
        var target = ScopeTarget.Create(targetHost, targetPort);
        return string.Equals(ActionName, actionName.Trim(), StringComparison.Ordinal)
            && ActionClass == actionClass
            && string.Equals(TargetHost, target.Host, StringComparison.Ordinal)
            && TargetPort == target.Port;
    }

    public void Approve(
        string approverId,
        AuditActorCategory approverCategory,
        DateTimeOffset decidedAtUtc,
        string? reason)
    {
        EnsurePending("approve");
        EnsureHuman(approverCategory, "approve");
        ValidateActor(approverId, nameof(approverId), MaxActorIdLength);

        if (string.Equals(approverId.Trim(), RequestedBy, StringComparison.Ordinal))
        {
            throw new SelfApprovalException(approverId.Trim());
        }

        var decidedAt = decidedAtUtc.ToUniversalTime();
        if (decidedAt > ExpiresAtUtc)
        {
            throw new InvalidApprovalStateException(Status, "approve", "The request has expired.");
        }

        if (reason is not null)
        {
            ValidateReason(reason, nameof(reason));
        }

        Status = ApprovalStatus.Approved;
        DecidedBy = approverId.Trim();
        DecidedAtUtc = decidedAt;
        DecisionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        Revision++;
    }

    public void Deny(
        string deciderId,
        AuditActorCategory deciderCategory,
        DateTimeOffset decidedAtUtc,
        string? reason)
    {
        EnsurePending("deny");
        EnsureHuman(deciderCategory, "deny");
        ValidateActor(deciderId, nameof(deciderId), MaxActorIdLength);
        if (reason is not null)
        {
            ValidateReason(reason, nameof(reason));
        }

        Status = ApprovalStatus.Denied;
        DecidedBy = deciderId.Trim();
        DecidedAtUtc = decidedAtUtc.ToUniversalTime();
        DecisionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        Revision++;
    }

    public void Consume(DateTimeOffset instant)
    {
        if (Status != ApprovalStatus.Approved)
        {
            throw new InvalidApprovalStateException(Status, "consume", "Only approved requests can be consumed.");
        }

        var now = instant.ToUniversalTime();
        if (now > ExpiresAtUtc)
        {
            throw new InvalidApprovalStateException(Status, "consume", "The approval has expired.");
        }

        Status = ApprovalStatus.Consumed;
        ConsumedAtUtc = now;
        Revision++;
    }

    private void EnsurePending(string operation)
    {
        if (Status != ApprovalStatus.Pending)
        {
            throw new InvalidApprovalStateException(Status, operation, "Only pending requests can be decided.");
        }
    }

    private static void EnsureHuman(AuditActorCategory category, string operation)
    {
        if (category != AuditActorCategory.Human)
        {
            throw new InvalidApprovalStateException(
                ApprovalStatus.Pending,
                operation,
                "Only a human actor may decide an approval.");
        }
    }

    private static void ValidateActionName(string actionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName, nameof(actionName));
        if (actionName.Trim().Length > MaxActionNameLength)
        {
            throw new ArgumentException("actionName is too long.", nameof(actionName));
        }
    }

    private static void ValidateReason(string reason, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason, parameterName);
        if (reason.Trim().Length > MaxReasonLength)
        {
            throw new ArgumentException($"{parameterName} is too long.", parameterName);
        }
    }

    private static void ValidateActor(string value, string parameterName, int maxLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (value.Trim().Length > maxLength)
        {
            throw new ArgumentException($"{parameterName} is too long.", parameterName);
        }
    }
}