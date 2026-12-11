using Trex.Domain.Governance;
using Trex.Domain.Graph;

namespace Trex.Domain.Agent;

public enum IntentKind
{
    Recon,
    Verify,
    Report,
    WrapUp
}

public enum IntentStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled
}

public enum IntentPolicyOutcome
{
    Allow,
    RequireApproval
}

/// <summary>
/// Durable typed work item. Identity and dedup key are application-owned; intent state is
/// persisted and claimed atomically by workers.
/// </summary>
public sealed class Intent
{
    private Intent(
        string tenantId,
        Guid engagementId,
        Guid id,
        Guid planId,
        string dedupKey,
        IntentKind kind,
        string goal,
        string? targetHost,
        int? targetPort,
        string? actionName,
        ActionClass? actionClass,
        string rationale,
        IntentStatus status,
        IntentPolicyOutcome policyOutcome,
        int attempts,
        string? claimedBy,
        DateTimeOffset? claimedAtUtc,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        long revision)
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        Id = id;
        PlanId = planId;
        DedupKey = dedupKey;
        Kind = kind;
        Goal = goal;
        TargetHost = targetHost;
        TargetPort = targetPort;
        ActionName = actionName;
        ActionClass = actionClass;
        Rationale = rationale;
        Status = status;
        PolicyOutcome = policyOutcome;
        Attempts = attempts;
        ClaimedBy = claimedBy;
        ClaimedAtUtc = claimedAtUtc;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Revision = revision;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid Id { get; }

    public Guid PlanId { get; }

    public string DedupKey { get; }

    public IntentKind Kind { get; }

    public string Goal { get; }

    public string? TargetHost { get; }

    public int? TargetPort { get; }

    public string? ActionName { get; }

    public ActionClass? ActionClass { get; }

    public string Rationale { get; }

    public IntentStatus Status { get; private set; }

    public IntentPolicyOutcome PolicyOutcome { get; }

    public int Attempts { get; private set; }

    public string? ClaimedBy { get; private set; }

    public DateTimeOffset? ClaimedAtUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public long Revision { get; private set; }

    public static Intent Create(
        string tenantId,
        Guid engagementId,
        Guid planId,
        IntentKind kind,
        string goal,
        string? targetHost,
        int? targetPort,
        string? actionName,
        ActionClass? actionClass,
        string rationale,
        IntentPolicyOutcome policyOutcome,
        DateTimeOffset createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(goal, nameof(goal));
        ArgumentException.ThrowIfNullOrWhiteSpace(rationale, nameof(rationale));
        if (planId == Guid.Empty)
        {
            throw new ArgumentException("An intent requires a plan id.", nameof(planId));
        }

        if (goal.Trim().Length > 1000 || rationale.Trim().Length > 1000)
        {
            throw new ArgumentException("Intent text is too long.");
        }

        if ((targetHost is null) != (actionName is null)
            || (targetHost is null) != (targetPort is null)
            || (actionName is null) != (actionClass is null))
        {
            throw new ArgumentException("Target and action fields must be provided together.");
        }

        if (targetHost is not null)
        {
            var target = Trex.Domain.Scope.ScopeTarget.Create(targetHost, targetPort!.Value);
            targetHost = target.Host;
            targetPort = target.Port;
            if (!Enum.IsDefined(actionClass!.Value))
            {
                throw new ArgumentException("Unknown action class.", nameof(actionClass));
            }
        }

        var dedupKey = ComputeDedupKey(kind, goal, targetHost, targetPort, actionName);
        var id = GraphIdentity.Create(tenantId, engagementId.ToString("D"), "intent", planId.ToString("D"), dedupKey);
        var now = createdAtUtc.ToUniversalTime();

        return new Intent(
            tenantId.Trim(),
            engagementId,
            id,
            planId,
            dedupKey,
            kind,
            goal.Trim(),
            targetHost,
            targetPort,
            actionName,
            actionClass,
            rationale.Trim(),
            IntentStatus.Pending,
            policyOutcome,
            0,
            null,
            null,
            now,
            now,
            0);
    }

    public static Intent Rehydrate(
        string tenantId,
        Guid engagementId,
        Guid id,
        Guid planId,
        string dedupKey,
        IntentKind kind,
        string goal,
        string? targetHost,
        int? targetPort,
        string? actionName,
        ActionClass? actionClass,
        string rationale,
        IntentStatus status,
        IntentPolicyOutcome policyOutcome,
        int attempts,
        string? claimedBy,
        DateTimeOffset? claimedAtUtc,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        long revision) =>
        new(
            tenantId,
            engagementId,
            id,
            planId,
            dedupKey,
            kind,
            goal,
            targetHost,
            targetPort,
            actionName,
            actionClass,
            rationale,
            status,
            policyOutcome,
            attempts,
            claimedBy,
            claimedAtUtc?.ToUniversalTime(),
            createdAtUtc.ToUniversalTime(),
            updatedAtUtc.ToUniversalTime(),
            revision);

    public void Claim(string workerId, DateTimeOffset claimedAtUtc)
    {
        if (Status != IntentStatus.Pending)
        {
            throw new InvalidOperationException($"Intent '{Id}' is {Status}, not Pending.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(workerId, nameof(workerId));
        Status = IntentStatus.Running;
        ClaimedBy = workerId.Trim();
        ClaimedAtUtc = claimedAtUtc.ToUniversalTime();
        Attempts++;
        UpdatedAtUtc = claimedAtUtc.ToUniversalTime();
        Revision++;
    }

    public void Complete(DateTimeOffset completedAtUtc)
    {
        if (Status != IntentStatus.Running)
        {
            throw new InvalidOperationException($"Intent '{Id}' is {Status}, not Running.");
        }

        Status = IntentStatus.Completed;
        UpdatedAtUtc = completedAtUtc.ToUniversalTime();
        Revision++;
    }

    /// <summary>Returns a stale running claim to Pending for retry after a restart.</summary>
    public void Requeue(DateTimeOffset updatedAtUtc)
    {
        if (Status != IntentStatus.Running)
        {
            throw new InvalidOperationException($"Intent '{Id}' is {Status}, not Running.");
        }

        Status = IntentStatus.Pending;
        ClaimedBy = null;
        ClaimedAtUtc = null;
        UpdatedAtUtc = updatedAtUtc.ToUniversalTime();
        Revision++;
    }

    public void Fail(DateTimeOffset failedAtUtc)
    {
        if (Status is IntentStatus.Completed or IntentStatus.Cancelled)
        {
            throw new InvalidOperationException($"Intent '{Id}' is terminal.");
        }

        Status = IntentStatus.Failed;
        UpdatedAtUtc = failedAtUtc.ToUniversalTime();
        Revision++;
    }

    public void Cancel(DateTimeOffset cancelledAtUtc)
    {
        if (Status is IntentStatus.Completed or IntentStatus.Cancelled)
        {
            throw new InvalidOperationException($"Intent '{Id}' is terminal.");
        }

        Status = IntentStatus.Cancelled;
        UpdatedAtUtc = cancelledAtUtc.ToUniversalTime();
        Revision++;
    }

    private static string ComputeDedupKey(
        IntentKind kind,
        string goal,
        string? targetHost,
        int? targetPort,
        string? actionName) =>
        GraphIdentity.Create(
            "intent",
            kind.ToString(),
            goal.Trim().ToLowerInvariant(),
            targetHost ?? string.Empty,
            targetPort?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            actionName ?? string.Empty).ToString("N");
}