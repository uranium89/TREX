using Trex.Application.Agent;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Api.Governance;

/// <summary>Maps domain records to presentation contracts without leaking secrets.</summary>
internal static class GovernanceMapper
{
    public static EngagementListItem ToListItem(Engagement engagement) => new(
        engagement.Id,
        engagement.Name,
        engagement.State,
        engagement.CreatedAtUtc,
        engagement.UpdatedAtUtc,
        engagement.TemplateId,
        engagement.TemplateVersion);

    public static EngagementDetailView ToDetail(
        Engagement engagement,
        RulesOfEngagement? approvedRoe,
        ActionPolicy? policy,
        BudgetSummary? budget,
        StopState? stop,
        IReadOnlyList<ApprovalRequest> pendingApprovals,
        string? targetUrl = null) => new(
        engagement.Id,
        engagement.Name,
        engagement.State,
        engagement.CreatedAtUtc,
        engagement.UpdatedAtUtc,
        engagement.TemplateId,
        engagement.TemplateVersion,
        approvedRoe is null ? null : ToSummary(approvedRoe),
        policy is null ? null : ToSummary(policy),
        budget,
        stop is null ? null : ToSummary(stop),
        pendingApprovals.Select(ToSummary).ToArray(),
        targetUrl);

    public static RoeSummary ToSummary(RulesOfEngagement roe) => new(
        roe.Id,
        roe.Version,
        roe.AmendsVersion,
        roe.Status,
        roe.AuthorizingParty,
        roe.ValidFromUtc,
        roe.ValidUntilUtc,
        roe.TimeZoneId,
        roe.AllowRules.Select(Describe).ToArray(),
        roe.DenyRules.Select(Describe).ToArray(),
        roe.PermittedActionClasses,
        roe.RateLimits.Select(ToSummary).ToArray(),
        roe.CreatedBy,
        roe.ApprovedBy,
        roe.ApprovedAtUtc,
        roe.CreatedAtUtc);

    public static RateLimitSummary ToSummary(RateLimit limit) =>
        new(limit.Name, limit.MaxActions, limit.Window);

    public static ActionPolicySummary ToSummary(ActionPolicy policy) => new(
        policy.Version,
        policy.UpdatedBy,
        policy.UpdatedAtUtc,
        new Dictionary<ActionClass, ApprovalMode>(policy.Modes));

    public static StopSummary ToSummary(StopState state) => new(
        state.Scope,
        state.IsStopped,
        state.Reason,
        state.StoppedBy,
        state.StoppedAtUtc,
        state.ClearedBy,
        state.ClearedAtUtc);

    public static ApprovalSummary ToSummary(ApprovalRequest approval) => new(
        approval.Id,
        approval.EngagementId,
        approval.ActionName,
        approval.ActionClass,
        approval.TargetHost,
        approval.TargetPort,
        approval.RequestedBy,
        approval.RequestReason,
        approval.RequestedAtUtc,
        approval.ExpiresAtUtc,
        approval.Status,
        approval.DecidedBy,
        approval.DecidedAtUtc,
        approval.DecisionReason);

    public static AuditEntryView ToView(AuditEntry entry) => new(
        entry.Sequence,
        entry.ActorId,
        entry.ActorCategory.ToString(),
        entry.Action,
        entry.OccurredAtUtc,
        entry.CorrelationId,
        entry.Outcome.ToString(),
        entry.Reason);

    public static ScopeDecisionView ToView(ScopeDecision decision) => new(
        decision.RequestedHost,
        decision.RequestedPort,
        decision.IsAllowed,
        decision.Reason,
        decision.MatchedRule is null ? null : Describe(decision.MatchedRule),
        decision.ResolvedAddresses,
        decision.RoeReference,
        decision.EvaluatedAtUtc,
        decision.ExpiresAtUtc);

    public static TemplateListItem ToListItem(EngagementTemplate template) => new(
        template.Id,
        template.Name,
        template.Version,
        template.Revision,
        new Dictionary<ActionClass, ApprovalMode>(template.ActionPolicyDefaults),
        template.Budget?.MaxActions,
        template.Budget?.MaxTokens,
        template.Budget is null ? null : (int)template.Budget.MaxDuration.TotalSeconds,
        template.RateLimits.Select(ToSummary).ToArray(),
        template.ToolProfiles);

    public static GraphView ToView(GraphSnapshot snapshot) => new(
        snapshot.Assets.Select(asset => new GraphAssetView(
            asset.Id, asset.Type, asset.Value, asset.Source, asset.Provenance, asset.DiscoveredAtUtc)).ToArray(),
        snapshot.AssetEdges.Select(edge => new GraphAssetEdgeView(
            edge.Id, edge.FromAssetId, edge.ToAssetId, edge.Relationship, edge.Provenance)).ToArray(),
        snapshot.Nodes.Select(node => new GraphNodeView(
            node.Id, node.Type, node.Key, node.Label, node.Coverage, node.Provenance,
            node.CreatedAtUtc, node.UpdatedAtUtc)).ToArray(),
        snapshot.NodeEdges.Select(edge => new GraphNodeEdgeView(
            edge.Id, edge.FromNodeId, edge.ToNodeId, edge.EdgeType, edge.Provenance)).ToArray(),
        snapshot.Anchors.Select(anchor => new GraphAnchorView(
            anchor.Id, anchor.NodeId, anchor.AssetId, anchor.EvidenceReference, anchor.Provenance)).ToArray());

    public static IntentView ToView(Trex.Domain.Agent.Intent intent) => new(
        intent.Id,
        intent.PlanId,
        intent.Kind,
        intent.Goal,
        intent.TargetHost,
        intent.TargetPort,
        intent.ActionName,
        intent.ActionClass,
        intent.Status,
        intent.PolicyOutcome,
        intent.Attempts,
        intent.ClaimedBy,
        intent.ClaimedAtUtc,
        intent.CreatedAtUtc,
        intent.UpdatedAtUtc);

    public static string Describe(ScopeRule rule) =>
        rule.Ports is null ? rule.Pattern : $"{rule.Pattern}:{rule.Ports.Value}";
}