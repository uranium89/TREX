using Trex.Application.Governance.Contracts;

namespace Trex.Application.Governance;

public sealed record InterceptionRuleView(
    Guid Id,
    Guid? EngagementId,
    string Name,
    string MatcherKind,
    string Pattern,
    string Action,
    string Reason,
    int Priority,
    bool Enabled);

public sealed record CreateInterceptionRuleRequest(
    Guid? EngagementId,
    string Name,
    string MatcherKind,
    string Pattern,
    string Action,
    string Reason,
    int Priority,
    bool Enabled = true);

public sealed record InterceptionRuleTestRequest(
    string MatcherKind,
    string Pattern,
    string Command);

public sealed record InterceptionRuleTestResult(
    bool Matched,
    string Reason,
    bool AutoAllowDenied);

public sealed record AssetInterceptionRuleView(
    Guid Id,
    string Pattern,
    string PatternKind,
    string GateMode,
    string Notes);

public sealed record CreateAssetInterceptionRuleRequest(
    string Pattern,
    string PatternKind,
    string GateMode,
    string Notes);

public sealed record ApprovalRecordPage(
    IReadOnlyList<ApprovalSummary> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record ApprovalRecordQuery(
    string? Status = null,
    string? DecidedBy = null,
    int Page = 1,
    int PageSize = 20);

public interface IGlobalApprovalQuery
{
    Task<ApprovalRecordPage> ListAsync(
        string tenantId,
        ApprovalRecordQuery query,
        CancellationToken cancellationToken = default);
}

public interface IInterceptionRuleStore
{
    Task<IReadOnlyList<InterceptionRuleView>> ListRulesAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<InterceptionRuleView> AddRuleAsync(
        string tenantId,
        CreateInterceptionRuleRequest request,
        CancellationToken cancellationToken = default);

    Task<InterceptionRuleView?> UpdateRuleAsync(
        string tenantId,
        Guid ruleId,
        CreateInterceptionRuleRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteRuleAsync(
        string tenantId,
        Guid ruleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AssetInterceptionRuleView>> ListAssetRulesAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<AssetInterceptionRuleView> AddAssetRuleAsync(
        string tenantId,
        CreateAssetInterceptionRuleRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAssetRuleAsync(
        string tenantId,
        Guid ruleId,
        CancellationToken cancellationToken = default);
}