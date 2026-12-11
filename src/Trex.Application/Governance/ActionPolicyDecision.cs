using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Governance;

/// <summary>Decision outcome for a proposed action.</summary>
public enum ActionPolicyOutcome
{
    Allow,
    Deny,
    RequireApproval
}

/// <summary>Structured action-policy decision with an auditable reason.</summary>
public sealed record ActionPolicyDecision
{
    private ActionPolicyDecision(
        ActionPolicyOutcome outcome,
        string reason,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        int policyVersion,
        ScopeDecision? scopeDecision,
        Guid? approvalId)
    {
        Outcome = outcome;
        Reason = reason;
        ActionName = actionName;
        ActionClass = actionClass;
        TargetHost = targetHost;
        TargetPort = targetPort;
        PolicyVersion = policyVersion;
        ScopeDecision = scopeDecision;
        ApprovalId = approvalId;
    }

    public ActionPolicyOutcome Outcome { get; }

    public string Reason { get; }

    public string ActionName { get; }

    public ActionClass ActionClass { get; }

    public string TargetHost { get; }

    public int TargetPort { get; }

    public int PolicyVersion { get; }

    public ScopeDecision? ScopeDecision { get; }

    public Guid? ApprovalId { get; }

    public bool IsAllowed => Outcome == ActionPolicyOutcome.Allow;

    public static ActionPolicyDecision Create(
        ActionPolicyOutcome outcome,
        string reason,
        string actionName,
        ActionClass actionClass,
        string targetHost,
        int targetPort,
        int policyVersion,
        ScopeDecision? scopeDecision,
        Guid? approvalId = null) =>
        new(
            outcome,
            reason,
            actionName,
            actionClass,
            targetHost,
            targetPort,
            policyVersion,
            scopeDecision,
            approvalId);
}