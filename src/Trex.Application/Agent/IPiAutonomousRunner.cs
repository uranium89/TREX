using Trex.Application.Llm;

namespace Trex.Application.Agent;

/// <summary>
/// One autonomous Pi cycle. Trusted instructions and bounded engagement context only: no
/// credentials, no raw target content, and no policy decisions that Pi could override.
/// </summary>
public sealed record PiAutonomousRunRequest(
    string TenantId,
    Guid EngagementId,
    ResolvedLlmProfile Profile,
    string? TargetUrl,
    IReadOnlyList<string> PermittedActionClasses,
    IReadOnlyList<string> AllowlistedTools,
    long? RemainingTokenBudget,
    int MaxTurns,
    string CorrelationId);

/// <summary>Bounded outcome of a Pi cycle, mapped onto the runner's own status vocabulary.</summary>
public sealed record PiAutonomousRunResult(
    RunnerCycleStatus Status,
    string Reason,
    int ToolCallsExecuted,
    long InputTokens,
    long OutputTokens,
    long TotalTokens,
    string? SummaryExcerpt);

/// <summary>Drives Pi as an autonomous outer agent over TREX's governed MCP tools.</summary>
public interface IPiAutonomousRunner
{
    Task<PiAutonomousRunResult> RunEngagementCycleAsync(
        PiAutonomousRunRequest request,
        CancellationToken cancellationToken = default);
}