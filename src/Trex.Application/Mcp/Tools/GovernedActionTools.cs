using System.Text.Json;

using Trex.Application.Agent;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Engagements;

namespace Trex.Application.Mcp.Tools;

/// <summary>
/// Governed action tool: executes an allowlisted assessment tool exclusively through
/// <see cref="IGovernedToolDispatcher"/>, which enforces scope, approval, stop state, rate
/// limits, evidence capture, and audit. Agents can never bypass that path. Allowed
/// <c>web.*</c> output is additionally ingested into redacted traffic, the graph, and
/// <c>Proposed</c> findings by <see cref="WebAssessmentResultIngestor"/>.
/// </summary>
public sealed class RunToolTool(
    IGovernedToolDispatcher dispatcher,
    WebAssessmentResultIngestor? ingestor = null) : McpGovernedToolBase
{
    public override string Name => "trex.run_tool";

    public override string Description =>
        "Execute an allowlisted assessment tool through the governed dispatcher. Scope, approval, "
        + "stop state, evidence capture, and audit all apply; denied or out-of-scope calls never reach the tool.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"},"toolName":{"type":"string"},"arguments":{"type":"string"},"approvalId":{"type":"string"}},"required":["engagementId","toolName"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.RunEngagement;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalGuid(arguments, "engagementId");
        if (engagementId is null)
        {
            return McpResult.Error("engagementId must be a UUID.");
        }

        var toolName = ReadOptionalString(arguments, "toolName");
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return McpResult.Error("toolName is required.");
        }

        var toolArguments = ParseArguments(ReadOptionalString(arguments, "arguments"));
        if (toolArguments is null)
        {
            return McpResult.Error("arguments must be a JSON object.");
        }

        var approvalId = ReadOptionalGuid(arguments, "approvalId");
        var correlationId = Guid.NewGuid().ToString("N");

        var result = await dispatcher
            .InvokeAsync(
                context.TenantId,
                engagementId.Value,
                toolName,
                toolArguments.Value,
                context.Actor,
                correlationId,
                approvalId,
                cancellationToken)
            .ConfigureAwait(false);

        WebAssessmentIngestSummary? ingestSummary = null;
        if (result.Outcome == ToolDispatchOutcome.Allowed
            && result.Execution is not null
            && ingestor is not null
            && toolName.StartsWith("web.", StringComparison.Ordinal))
        {
            ingestSummary = await ingestor
                .IngestAsync(
                    context.TenantId,
                    engagementId.Value,
                    toolName,
                    result.Execution,
                    context.Actor,
                    correlationId,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return result.Outcome switch
        {
            ToolDispatchOutcome.Allowed => AllowedResult(result, ingestSummary),
            ToolDispatchOutcome.RequireApproval => McpResult.Error($"Approval required: {result.Reason}"),
            ToolDispatchOutcome.Denied => McpResult.Error($"Denied: {result.Reason}"),
            _ => McpResult.Error($"Failed: {result.Reason}")
        };
    }

    private static CallToolResult AllowedResult(
        ToolDispatchResult result,
        WebAssessmentIngestSummary? ingestSummary) =>
        ingestSummary is null
            ? McpResult.Ok(new
            {
                outcome = "allowed",
                toolName = result.ToolName,
                toolVersion = result.ToolVersion,
                output = FrameToolOutput(result.Execution?.Output),
                evidenceReferences = result.Execution?.EvidenceReferences
            })
            : McpResult.Ok(new
            {
                outcome = "allowed",
                toolName = result.ToolName,
                toolVersion = result.ToolVersion,
                output = FrameToolOutput(result.Execution?.Output),
                evidenceReferences = result.Execution?.EvidenceReferences,
                ingestSummary = new
                {
                    accepted = ingestSummary.Accepted,
                    ingestSummary.FlowsPersisted,
                    ingestSummary.EndpointsAdded,
                    ingestSummary.FindingsProposed
                }
            });

    /// <summary>
    /// Tool output is target-derived and untrusted: it reaches the agent only as a
    /// nonce-tagged, redacted, bounded data frame.
    /// </summary>
    private static string? FrameToolOutput(string? output) =>
        output is null
            ? null
            : UntrustedContentPolicy.Frame("tool-output", output, maxLength: 16_000).FramedText;

    private static JsonElement? ParseArguments(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return JsonSerializer.SerializeToElement(new { });
        }

        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Governed action tool: advances an engagement lifecycle. Only pause/resume/complete/abort are
/// agent-usable; approval-gating transitions (submit/approve/return) and start remain human-only.
/// Resume requires a current approved Rules of Engagement.
/// </summary>
public sealed class TransitionEngagementTool(
    EngagementService engagements,
    RoeService roe,
    IClock clock) : McpGovernedToolBase
{
    public override string Name => "trex.transition_engagement";

    public override string Description =>
        "Advance an engagement lifecycle (pause/resume/complete/abort). Start and approval-gating "
        + "transitions remain human-only.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"},"transition":{"type":"string","enum":["pause","resume","complete","abort"]}},"required":["engagementId","transition"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.RunEngagement;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalGuid(arguments, "engagementId");
        if (engagementId is null)
        {
            return McpResult.Error("engagementId must be a UUID.");
        }

        var kind = ReadOptionalString(arguments, "transition") switch
        {
            "pause" => EngagementTransitionKind.Pause,
            "resume" => EngagementTransitionKind.Resume,
            "complete" => EngagementTransitionKind.Complete,
            "abort" => EngagementTransitionKind.Abort,
            _ => (EngagementTransitionKind?)null
        };
        if (kind is null)
        {
            return McpResult.Error("Unsupported transition.");
        }

        IEngagementAuthorization? authorization = null;
        if (kind == EngagementTransitionKind.Resume)
        {
            authorization = await roe
                .GetAuthorizationAsync(context.TenantId, engagementId.Value, clock.UtcNow, cancellationToken)
                .ConfigureAwait(false);
            if (authorization is null)
            {
                return McpResult.Error("A current approved Rules of Engagement is required.");
            }
        }

        try
        {
            var engagement = await engagements
                .TransitionAsync(
                    context.TenantId,
                    engagementId.Value,
                    kind.Value,
                    context.Actor,
                    Guid.NewGuid().ToString("N"),
                    reason: null,
                    authorization,
                    cancellationToken)
                .ConfigureAwait(false);
            return McpResult.Ok(new { id = engagement.Id, state = engagement.State.ToString() });
        }
        catch (EngagementNotFoundException)
        {
            return McpResult.Error("Engagement not found.");
        }
        catch (InvalidEngagementTransitionException exception)
        {
            return McpResult.Error(exception.Message);
        }
        catch (AuthorizationMissingException exception)
        {
            return McpResult.Error(exception.Message);
        }
    }
}