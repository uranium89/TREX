using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Tools;

namespace Trex.Application.Tools;

/// <summary>
/// The only path from a model proposal to tool execution. Every call is checked against the
/// engagement allowlist, strict argument schema, stop state, approved RoE, scope, action
/// policy/approval, and evidence/audit paths before the sandbox is invoked.
/// </summary>
public sealed class GovernedToolDispatcher : IGovernedToolDispatcher
{
    private readonly IToolRegistryRepository _repository;
    private readonly ActionPolicyEvaluator _policy;
    private readonly KillSwitchService _killSwitch;
    private readonly IToolExecutionSandbox _sandbox;
    private readonly IToolEvidenceCapture _evidence;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public GovernedToolDispatcher(
        IToolRegistryRepository repository,
        ActionPolicyEvaluator policy,
        KillSwitchService killSwitch,
        IToolExecutionSandbox sandbox,
        IToolEvidenceCapture evidence,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _killSwitch = killSwitch ?? throw new ArgumentNullException(nameof(killSwitch));
        _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<ToolDispatchResult> InvokeAsync(
        string tenantId,
        Guid engagementId,
        string toolName,
        JsonElement arguments,
        ActorContext actor,
        string correlationId,
        Guid? approvalId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var tool = await _repository
            .FindLatestToolAsync(tenantId, toolName, cancellationToken)
            .ConfigureAwait(false);

        if (tool is null || !tool.IsEnabled)
        {
            return await DenyAsync(
                tenantId, engagementId, toolName, 0, "Tool is not registered or is disabled.",
                actor, correlationId, cancellationToken).ConfigureAwait(false);
        }

        var allowlist = await _repository
            .FindAllowlistAsync(tenantId, engagementId, tool.Id, cancellationToken)
            .ConfigureAwait(false);

        if (allowlist is null || !allowlist.IsEnabled || allowlist.ToolVersion != tool.Version)
        {
            return await DenyAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.Version,
                "Tool version is not allowlisted for this engagement.",
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        try
        {
            JsonSchemaValidator.ValidateArguments(tool.ParametersSchema, arguments);
        }
        catch (ToolSchemaException exception)
        {
            return await DenyAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.Version,
                $"Tool arguments failed schema validation: {exception.Message}",
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        if (!TryReadTarget(tool, arguments, out var host, out var port, out var targetError))
        {
            return await DenyAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.Version,
                targetError,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await _killSwitch
                .EnsureNotStoppedAsync(tenantId, engagementId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is WorkBlockedException)
        {
            return await DenyAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.Version,
                exception.Message,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var decision = await _policy
            .EvaluateAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.ActionClass,
                host,
                port,
                actor,
                correlationId,
                approvalId,
                cancellationToken)
            .ConfigureAwait(false);

        if (decision.Outcome == ActionPolicyOutcome.RequireApproval)
        {
            return await DenyAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.Version,
                decision.Reason,
                actor,
                correlationId,
                cancellationToken,
                ToolDispatchOutcome.RequireApproval).ConfigureAwait(false);
        }

        if (decision.Outcome != ActionPolicyOutcome.Allow)
        {
            return await DenyAsync(
                tenantId,
                engagementId,
                tool.Name,
                tool.Version,
                decision.Reason,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var execution = await _sandbox
                .ExecuteAsync(tool, arguments, cancellationToken)
                .ConfigureAwait(false);

            var evidenceReference = await _evidence
                .CaptureAsync(
                    new ToolExecutionEvidence(
                        tenantId,
                        engagementId,
                        tool.Id,
                        tool.Name,
                        tool.Version,
                        host,
                        port,
                        execution.IsError,
                        execution.Output),
                    cancellationToken)
                .ConfigureAwait(false);

            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "tool.invoked",
                $"Tool '{tool.Name}' v{tool.Version} executed against {host}:{port}; evidence {evidenceReference}.",
                correlationId,
                execution.IsError ? AuditOutcome.Denied : AuditOutcome.Allowed,
                cancellationToken).ConfigureAwait(false);

            return new ToolDispatchResult(
                execution.IsError ? ToolDispatchOutcome.Failed : ToolDispatchOutcome.Allowed,
                execution.IsError ? "Tool returned an error." : "Tool executed.",
                tool.Name,
                tool.Version,
                decision.ScopeDecision,
                execution with { EvidenceReferences = [evidenceReference] });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "tool.failed",
                $"Tool '{tool.Name}' v{tool.Version} failed before evidence was captured: {exception.GetType().Name}.",
                correlationId,
                AuditOutcome.Denied,
                CancellationToken.None).ConfigureAwait(false);
            return new ToolDispatchResult(
                ToolDispatchOutcome.Failed,
                "Tool execution or evidence capture failed.",
                tool.Name,
                tool.Version,
                decision.ScopeDecision,
                null);
        }
    }

    private static bool TryReadTarget(
        ToolDefinition tool,
        JsonElement arguments,
        out string host,
        out int port,
        out string error)
    {
        host = string.Empty;
        port = 0;
        error = string.Empty;

        if (!arguments.TryGetProperty(tool.TargetHostArgument, out var hostElement)
            || hostElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(hostElement.GetString()))
        {
            error = "Tool target host argument is missing or invalid.";
            return false;
        }

        if (!arguments.TryGetProperty(tool.TargetPortArgument, out var portElement)
            || !portElement.TryGetInt32(out port)
            || port is < 1 or > 65535)
        {
            error = "Tool target port argument is missing or invalid.";
            return false;
        }

        host = hostElement.GetString()!;
        return true;
    }

    private async Task<ToolDispatchResult> DenyAsync(
        string tenantId,
        Guid engagementId,
        string toolName,
        int toolVersion,
        string reason,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken,
        ToolDispatchOutcome outcome = ToolDispatchOutcome.Denied)
    {
        await AuditAsync(
            tenantId,
            engagementId,
            actor,
            "tool.dispatch.denied",
            $"Tool '{toolName}' v{toolVersion} {outcome}: {reason}",
            correlationId,
            outcome == ToolDispatchOutcome.RequireApproval
                ? AuditOutcome.ApprovalRequired
                : AuditOutcome.Denied,
            cancellationToken).ConfigureAwait(false);

        return new ToolDispatchResult(outcome, reason, toolName, toolVersion, null, null);
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}