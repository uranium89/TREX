using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Sandbox;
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
    private readonly IApprovalRepository _approvals;
    private readonly IRoeRepository _roeRepository;
    private readonly RateLimitService _rateLimits;
    private readonly KillSwitchService _killSwitch;
    private readonly IToolExecutionSandbox _sandbox;
    private readonly IToolEvidenceCapture _evidence;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly IEngagementRepository? _engagements;
    private readonly HostNoiseGovernor? _noise;
    private readonly BoundedRetryPolicy _retry;

    public GovernedToolDispatcher(
        IToolRegistryRepository repository,
        ActionPolicyEvaluator policy,
        IApprovalRepository approvals,
        IRoeRepository roeRepository,
        RateLimitService rateLimits,
        KillSwitchService killSwitch,
        IToolExecutionSandbox sandbox,
        IToolEvidenceCapture evidence,
        AuditService audit,
        IClock clock,
        IEngagementRepository? engagements = null,
        HostNoiseGovernor? noise = null,
        BoundedRetryPolicy? retry = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _rateLimits = rateLimits ?? throw new ArgumentNullException(nameof(rateLimits));
        _killSwitch = killSwitch ?? throw new ArgumentNullException(nameof(killSwitch));
        _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _engagements = engagements;
        _noise = noise;
        _retry = retry ?? new BoundedRetryPolicy();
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

        if (_engagements is not null)
        {
            var engagement = await _engagements
                .FindAsync(tenantId, engagementId, cancellationToken)
                .ConfigureAwait(false);
            if (engagement is null || engagement.State != Trex.Domain.Engagements.EngagementState.Running)
            {
                return await DenyAsync(
                    tenantId,
                    engagementId,
                    tool.Name,
                    tool.Version,
                    engagement is null
                        ? "Engagement was not found."
                        : $"Engagement is not Running (state {engagement.State}).",
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);
            }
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

        var roe = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        if (roe is null || !roe.IsValidAt(_clock.UtcNow))
        {
            return await DenyAsync(
                tenantId, engagementId, tool.Name, tool.Version,
                "A current approved Rules of Engagement is required.",
                actor, correlationId, cancellationToken).ConfigureAwait(false);
        }

        var rateCheck = await _rateLimits.CheckAsync(
            tenantId,
            engagementId,
            roe.RateLimits,
            "tool",
            1,
            _clock.UtcNow,
            cancellationToken).ConfigureAwait(false);
        if (!rateCheck.Allowed)
        {
            return await DenyAsync(
                tenantId, engagementId, tool.Name, tool.Version,
                rateCheck.Reason, actor, correlationId, cancellationToken).ConfigureAwait(false);
        }

        var effectiveApproval = approvalId;
        if (effectiveApproval is null)
        {
            effectiveApproval = (await _approvals
                .FindApprovedForActionAsync(
                    tenantId,
                    engagementId,
                    tool.Name,
                    tool.ActionClass,
                    host,
                    port,
                    _clock.UtcNow,
                    cancellationToken)
                .ConfigureAwait(false))?.Id;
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
                effectiveApproval,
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

        var rateConsume = await _rateLimits
            .TryConsumeAsync(
                tenantId,
                engagementId,
                roe.RateLimits,
                "tool",
                1,
                _clock.UtcNow,
                cancellationToken)
            .ConfigureAwait(false);
        if (!rateConsume.Allowed)
        {
            return await DenyAsync(
                tenantId, engagementId, tool.Name, tool.Version,
                rateConsume.Reason, actor, correlationId, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var (execution, noiseReason) = await ExecuteWithNoiseAsync(
                tenantId,
                engagementId,
                tool,
                arguments,
                host,
                port,
                roe,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
            if (execution is null)
            {
                return await DenyAsync(
                    tenantId,
                    engagementId,
                    tool.Name,
                    tool.Version,
                    noiseReason,
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);
            }

            var captured = await _evidence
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
                        execution.Output,
                        actor.Id,
                        correlationId,
                        arguments.GetRawText()),
                    cancellationToken)
                .ConfigureAwait(false);

            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "tool.invoked",
                $"Tool '{tool.Name}' v{tool.Version} executed against {host}:{port}; evidence {captured.Reference}. {captured.Summary}",
                correlationId,
                execution.IsError ? AuditOutcome.Denied : AuditOutcome.Allowed,
                cancellationToken).ConfigureAwait(false);

            return new ToolDispatchResult(
                execution.IsError ? ToolDispatchOutcome.Failed : ToolDispatchOutcome.Allowed,
                execution.IsError
                    ? $"Tool returned an error. {captured.Summary}"
                    : captured.Complete
                        ? "Tool executed."
                        : $"Tool executed; {captured.Summary}",
                tool.Name,
                tool.Version,
                decision.ScopeDecision,
                execution with { EvidenceReferences = [captured.Reference] });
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

    private async Task<(ToolExecutionResult? Execution, string Reason)> ExecuteWithNoiseAsync(
        string tenantId,
        Guid engagementId,
        ToolDefinition tool,
        JsonElement arguments,
        string host,
        int port,
        RulesOfEngagement roe,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var context = new ToolExecutionContext(
            tenantId, engagementId, correlationId, host, port);
        var policy = HostNoisePolicy.FromRoe(roe.RateLimits);
        for (var attempt = 1; ; attempt++)
        {
            IHostNoiseLease? lease = null;
            if (_noise is not null)
            {
                var acquisition = await _noise
                    .TryAcquireAsync(
                        tenantId,
                        engagementId,
                        host,
                        policy,
                        _clock.UtcNow,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!acquisition.Allowed)
                {
                    return (null, acquisition.Reason);
                }

                lease = acquisition.Lease;
            }

            ToolExecutionResult execution;
            try
            {
                execution = await _sandbox
                    .ExecuteAsync(tool, arguments, context, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                if (lease is not null)
                {
                    await lease.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (!_retry.ShouldRetry(attempt, execution.StatusCode))
            {
                return (execution, string.Empty);
            }

            // A stop or an expired RoE must end retries immediately.
            try
            {
                await _killSwitch
                    .EnsureNotStoppedAsync(tenantId, engagementId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (WorkBlockedException exception)
            {
                return (null, exception.Message);
            }

            var currentRoe = await _roeRepository
                .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
                .ConfigureAwait(false);
            if (currentRoe is null || !currentRoe.IsValidAt(_clock.UtcNow))
            {
                return (null, "The Rules of Engagement window is no longer valid; retry cancelled.");
            }

            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                "tool.retry",
                $"Tool '{tool.Name}' returned transient status {execution.StatusCode}; retry {attempt + 1} of {_retry.MaxAttempts}.",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            await Task.Delay(_retry.DelayFor(attempt), cancellationToken).ConfigureAwait(false);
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