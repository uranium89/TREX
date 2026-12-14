namespace Trex.Application.Llm;

/// <summary>Token usage reported by the Pi harness for one run.</summary>
public sealed record PiBridgeTokenUsage(
    long InputTokens,
    long OutputTokens,
    long TotalTokens);

/// <summary>Single-turn completion request forwarded to the Pi harness.</summary>
public sealed record PiBridgeCompletionRequest(
    string Prompt,
    string? SystemPrompt = null,
    string? ModelId = null,
    string? ThinkingMode = null,
    int? TimeoutSeconds = null);

public sealed record PiBridgeCompletionResult(
    string Text,
    PiBridgeTokenUsage Usage,
    string Status);

/// <summary>Autonomous agent-run request forwarded to the Pi harness.</summary>
public sealed record PiBridgeAgentRunRequest(
    string RunId,
    string EngagementId,
    string SystemPrompt,
    string Prompt,
    string? ModelId = null,
    string? ThinkingMode = null,
    int? MaxTurns = null,
    int? TimeoutSeconds = null);

/// <summary>
/// Bounded result of one Pi agent run. <see cref="Status"/> is one of
/// <c>Completed</c>, <c>ApprovalRequired</c>, <c>Failed</c>, or <c>Aborted</c>.
/// </summary>
public sealed record PiBridgeAgentRunResult(
    string Status,
    string SummaryText,
    int ToolCallsExecuted,
    PiBridgeTokenUsage Usage,
    IReadOnlyList<string> Trace);