using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Llm;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Agent;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Graph;

namespace Trex.Application.Agent;

/// <summary>
/// One bounded runner cycle for a single Running engagement: process planner triggers (or a
/// deterministic baseline plan when no LLM provider exists), execute pending intents through
/// the worker, and mark the goal explored when all intents are terminal. Every cycle is gated
/// by WorkGate (kill switch + approved, in-window RoE) and honours the stop cancellation token.
/// </summary>
public sealed class EngagementRunnerCoordinator
{
    public const string RunnerWorkerPrefix = "runner";
    public const string DeterministicGraphVersion = "runner-v1";
    private const long PiCycleEstimatedTokens = 4_096;

    private readonly IEngagementRepository _engagements;
    private readonly IRoeRepository _roeRepository;
    private readonly RoeService _roe;
    private readonly WorkGate _workGate;
    private readonly PlannerTriggerService _triggers;
    private readonly WorkerService _workers;
    private readonly IPlanRepository _plans;
    private readonly IGraphRepository _graph;
    private readonly IEngagementWorkspaceService _workspace;
    private readonly IToolRegistryRepository _registry;
    private readonly ITrafficFlowRepository _traffic;
    private readonly FindingService _findings;
    private readonly LlmGatewayOptions _llm;
    private readonly AssessmentRunnerOptions _options;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ILlmProfileResolver? _profileResolver;
    private readonly IPiAutonomousRunner? _piRunner;
    private readonly BudgetService? _budgets;

    public EngagementRunnerCoordinator(
        IEngagementRepository engagements,
        IRoeRepository roeRepository,
        RoeService roe,
        WorkGate workGate,
        PlannerTriggerService triggers,
        WorkerService workers,
        IPlanRepository plans,
        IGraphRepository graph,
        IEngagementWorkspaceService workspace,
        IToolRegistryRepository registry,
        ITrafficFlowRepository traffic,
        FindingService findings,
        LlmGatewayOptions llm,
        AssessmentRunnerOptions options,
        AuditService audit,
        IClock clock,
        ILlmProfileResolver? profileResolver = null,
        IPiAutonomousRunner? piRunner = null,
        BudgetService? budgets = null)
    {
        _engagements = engagements ?? throw new ArgumentNullException(nameof(engagements));
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _roe = roe ?? throw new ArgumentNullException(nameof(roe));
        _workGate = workGate ?? throw new ArgumentNullException(nameof(workGate));
        _triggers = triggers ?? throw new ArgumentNullException(nameof(triggers));
        _workers = workers ?? throw new ArgumentNullException(nameof(workers));
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _traffic = traffic ?? throw new ArgumentNullException(nameof(traffic));
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _llm = llm ?? throw new ArgumentNullException(nameof(llm));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _profileResolver = profileResolver;
        _piRunner = piRunner;
        _budgets = budgets;
    }

    public async Task<RunnerCycleSummary> RunCycleAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        var engagement = await _engagements
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);

        if (engagement.State != EngagementState.Running)
        {
            return await SummaryAsync(
                tenantId,
                engagementId,
                engagement.State,
                RunnerCycleStatus.Blocked,
                $"The runner only executes Running engagements (current: {engagement.State}).",
                0, 0, 0, 0,
                cancellationToken).ConfigureAwait(false);
        }

        if (await _roe
                .GetAuthorizationAsync(tenantId, engagementId, _clock.UtcNow, cancellationToken)
                .ConfigureAwait(false) is null)
        {
            return await SummaryAsync(
                tenantId,
                engagementId,
                engagement.State,
                RunnerCycleStatus.Blocked,
                "A current approved Rules of Engagement is required.",
                0, 0, 0, 0,
                cancellationToken).ConfigureAwait(false);
        }

        WorkLease lease;
        try
        {
            lease = await _workGate
                .AcquireAsync(
                    tenantId, engagementId, Guid.NewGuid(), correlationId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (WorkBlockedException exception)
        {
            return await SummaryAsync(
                tenantId,
                engagementId,
                engagement.State,
                RunnerCycleStatus.Blocked,
                exception.Message,
                0, 0, 0, 0,
                cancellationToken).ConfigureAwait(false);
        }

        using (lease)
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, lease.Token))
        {
            var resolvedProfiles = _profileResolver is null
                ? []
                : await _profileResolver
                    .ResolveForEngagementAsync(tenantId, engagementId, linked.Token)
                    .ConfigureAwait(false);
            if (resolvedProfiles.Count > 0 && resolvedProfiles[0].IsPiHarness)
            {
                return await RunPiCycleAsync(
                        tenantId,
                        engagementId,
                        engagement.State,
                        profile: resolvedProfiles[0],
                        correlationId,
                        linked.Token)
                    .ConfigureAwait(false);
            }

            var planned = 0;
            if (resolvedProfiles.Count > 0 || _llm.Profiles.Count > 0)
            {
                while (await _triggers
                        .ProcessNextForAsync(tenantId, engagementId, linked.Token)
                        .ConfigureAwait(false) is { } plan)
                {
                    planned += plan.Intents.Count;
                    if (plan.Status is PlanStatus.Blocked)
                    {
                        break;
                    }
                }
            }
            else if (_options.AllowDeterministicFallback)
            {
                planned += await PlanDeterministicAsync(
                    tenantId, engagementId, actor, correlationId, linked.Token)
                    .ConfigureAwait(false);
            }

            var concurrency = (await _workspace
                    .GetConcurrencyAsync(tenantId, linked.Token)
                    .ConfigureAwait(false))
                .MaxConcurrentWorkers;
            var executed = 0;
            var completed = 0;
            var failed = 0;
            for (var index = 0; index < concurrency; index++)
            {
                var run = await _workers
                    .RunOnceAsync(
                        tenantId,
                        engagementId,
                        $"{RunnerWorkerPrefix}-{index}",
                        actor,
                        correlationId,
                        linked.Token)
                    .ConfigureAwait(false);
                if (run.Status == WorkerRunStatus.NoWork)
                {
                    break;
                }

                executed++;
                if (run.Status == WorkerRunStatus.Completed)
                {
                    completed++;
                }
                else if (run.Status is WorkerRunStatus.Failed
                    or WorkerRunStatus.Blocked
                    or WorkerRunStatus.BudgetExhausted
                    or WorkerRunStatus.InvalidModelOutput)
                {
                    failed++;
                }

                if (run.Status is WorkerRunStatus.Blocked or WorkerRunStatus.Cancelled)
                {
                    break;
                }
            }

            var intents = await _plans
                .ListIntentsAsync(tenantId, engagementId, linked.Token)
                .ConfigureAwait(false);
            var allTerminal = intents.Count > 0
                && intents.All(intent => intent.Status is IntentStatus.Completed
                    or IntentStatus.Failed
                    or IntentStatus.Cancelled);
            if (allTerminal)
            {
                await MarkGoalsExploredAsync(tenantId, engagementId, linked.Token)
                    .ConfigureAwait(false);
                await _audit
                    .AppendAsync(
                        new AuditEntryDraft
                        {
                            TenantId = tenantId,
                            EngagementId = engagementId.ToString("D"),
                            ActorId = actor.Id,
                            ActorCategory = actor.Category,
                            Action = "runner.cycle.completed",
                            OccurredAtUtc = _clock.UtcNow,
                            CorrelationId = correlationId,
                            Outcome = AuditOutcome.Allowed,
                            Reason = $"All {intents.Count} intents reached a terminal state."
                        },
                        linked.Token)
                    .ConfigureAwait(false);
            }

            var status = planned == 0 && executed == 0
                ? RunnerCycleStatus.NoWork
                : RunnerCycleStatus.Completed;
            return await SummaryAsync(
                tenantId,
                engagementId,
                engagement.State,
                status,
                status == RunnerCycleStatus.NoWork
                    ? "No planner work or pending intents."
                    : "Runner cycle executed.",
                planned, executed, completed, failed,
                linked.Token).ConfigureAwait(false);
        }
    }

    public async Task<RunnerStatusView> GetStatusAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var engagement = await _engagements
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);
        var intents = await _plans
            .ListIntentsAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var traffic = await _traffic
            .SearchAsync(
                tenantId,
                new TrafficFlowQuery(EngagementId: engagementId, Page: 1, PageSize: 20),
                cancellationToken)
            .ConfigureAwait(false);
        var findings = await _findings
            .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var lastActivity = intents.Count == 0
            ? engagement.UpdatedAtUtc
            : intents.Max(intent => intent.UpdatedAtUtc);

        return new RunnerStatusView(
            engagementId,
            engagement.State,
            intents.Count(intent => intent.Status == IntentStatus.Pending),
            intents.Count(intent => intent.Status == IntentStatus.Running),
            intents.Count(intent => intent.Status == IntentStatus.Completed),
            intents.Count(intent => intent.Status == IntentStatus.Failed),
            traffic.Total,
            findings.Count,
            lastActivity);
    }

    private async Task<int> PlanDeterministicAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var targetUrl = await _workspace
            .GetTargetUrlAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(targetUrl))
        {
            return 0;
        }

        var target = Trex.Domain.Scope.WebTargetUrl.Parse(targetUrl);
        var planKey = $"runner:{engagementId:N}:{target.NormalizedUrl}";
        var existing = await _plans
            .FindByKeyAsync(tenantId, engagementId, planKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return 0;
        }

        var roe = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var toolNames = new List<string> { "web.http_inspect", "web.passive_checks" };
        if (roe?.PermittedActionClasses.Contains(ActionClass.ActiveRead) == true)
        {
            toolNames.Add("web.crawl_links");
        }

        var now = _clock.UtcNow;
        var plan = Plan.Create(
            tenantId,
            engagementId,
            planKey,
            $"Assess {target.NormalizedUrl}",
            DeterministicGraphVersion,
            $"Deterministic baseline web plan by {actor.Id}; no LLM provider is configured.",
            "deterministic",
            now);
        var intents = new List<Intent>();
        foreach (var toolName in toolNames)
        {
            var tool = await _registry
                .FindLatestToolAsync(tenantId, toolName, cancellationToken)
                .ConfigureAwait(false);
            if (tool is null || !tool.IsEnabled)
            {
                continue;
            }

            var allowlist = await _registry
                .FindAllowlistAsync(tenantId, engagementId, tool.Id, cancellationToken)
                .ConfigureAwait(false);
            if (allowlist is null || !allowlist.IsEnabled || allowlist.ToolVersion != tool.Version)
            {
                continue;
            }

            intents.Add(Intent.Create(
                tenantId,
                engagementId,
                plan.Id,
                IntentKind.Recon,
                $"Run {tool.Name} against {target.NormalizedUrl}",
                target.Host,
                target.Port,
                tool.Name,
                tool.ActionClass,
                "Deterministic baseline step; governed by scope, RoE, policy, and allowlist.",
                IntentPolicyOutcome.Allow,
                now));
        }

        if (intents.Count == 0)
        {
            return 0;
        }

        await _plans.SaveAsync(plan, intents, cancellationToken).ConfigureAwait(false);
        await _audit
            .AppendAsync(
                new AuditEntryDraft
                {
                    TenantId = tenantId,
                    EngagementId = engagementId.ToString("D"),
                    ActorId = actor.Id,
                    ActorCategory = actor.Category,
                    Action = "runner.plan.deterministic",
                    OccurredAtUtc = now,
                    CorrelationId = correlationId,
                    Outcome = AuditOutcome.Allowed,
                    Reason = $"Deterministic web plan created with {intents.Count} intents."
                },
                cancellationToken)
            .ConfigureAwait(false);
        return intents.Count;
    }

    private async Task<RunnerCycleSummary> RunPiCycleAsync(
        string tenantId,
        Guid engagementId,
        EngagementState state,
        ResolvedLlmProfile profile,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (_piRunner is null)
        {
            return await SummaryAsync(
                    tenantId,
                    engagementId,
                    state,
                    RunnerCycleStatus.Blocked,
                    "Pi harness runner is not configured or enabled.",
                    0, 0, 0, 0,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var targetUrl = await _workspace
            .GetTargetUrlAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var approvedRoe = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var permittedActionClasses = approvedRoe?.PermittedActionClasses
            .Select(actionClass => actionClass.ToString())
            .ToArray() ?? [];
        var allowlistedTools = await ListAllowlistedToolNamesAsync(
                tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        BudgetReservation? reservation = null;
        long? remainingTokenBudget = null;
        if (_budgets is not null)
        {
            var decision = await _budgets
                .ReserveAsync(
                    tenantId,
                    engagementId,
                    $"{RunnerWorkerPrefix}-pi",
                    $"pi-cycle-{Guid.NewGuid():N}",
                    PiCycleEstimatedTokens,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!decision.Allowed || decision.Reservation is null)
            {
                await AppendPiAuditAsync(
                        tenantId, engagementId, correlationId,
                        "runner.pi_cycle.blocked", AuditOutcome.Denied, decision.Reason,
                        cancellationToken)
                    .ConfigureAwait(false);
                return await SummaryAsync(
                        tenantId,
                        engagementId,
                        state,
                        RunnerCycleStatus.Blocked,
                        decision.Reason,
                        0, 0, 0, 0,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            reservation = decision.Reservation;
            remainingTokenBudget = reservation.EngagementUsage.TokensRemaining;
        }

        PiAutonomousRunResult result;
        try
        {
            result = await _piRunner
                .RunEngagementCycleAsync(
                    new PiAutonomousRunRequest(
                        tenantId,
                        engagementId,
                        profile,
                        targetUrl,
                        permittedActionClasses,
                        allowlistedTools,
                        remainingTokenBudget,
                        _options.PiMaxTurns,
                        correlationId),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            if (reservation is not null && _budgets is not null)
            {
                await _budgets
                    .ReconcileAsync(tenantId, reservation.Id, 0, isEstimated: true, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            throw;
        }

        if (reservation is not null && _budgets is not null)
        {
            await _budgets
                .ReconcileAsync(
                    tenantId,
                    reservation.Id,
                    Math.Max(0, result.TotalTokens),
                    isEstimated: false,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }

        var succeeded = result.Status is RunnerCycleStatus.Completed or RunnerCycleStatus.NoWork;
        await AppendPiAuditAsync(
                tenantId,
                engagementId,
                correlationId,
                succeeded ? "runner.pi_cycle.completed" : "runner.pi_cycle.blocked",
                succeeded ? AuditOutcome.Allowed : AuditOutcome.Denied,
                result.Reason,
                CancellationToken.None)
            .ConfigureAwait(false);

        return await SummaryAsync(
                tenantId,
                engagementId,
                state,
                result.Status,
                result.Reason,
                0,
                result.ToolCallsExecuted,
                result.Status == RunnerCycleStatus.Completed ? result.ToolCallsExecuted : 0,
                result.Status == RunnerCycleStatus.Failed ? 1 : 0,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>> ListAllowlistedToolNamesAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken)
    {
        var allowlist = await _registry
            .ListAllowlistAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var names = new List<string>();
        foreach (var entry in allowlist.Where(item => item.IsEnabled))
        {
            var tool = await _registry
                .FindToolAsync(tenantId, entry.ToolId, cancellationToken)
                .ConfigureAwait(false);
            if (tool is not null && tool.IsEnabled && tool.Version == entry.ToolVersion)
            {
                names.Add(tool.Name);
            }
        }

        return names;
    }

    private Task<AuditEntry> AppendPiAuditAsync(
        string tenantId,
        Guid engagementId,
        string correlationId,
        string action,
        AuditOutcome outcome,
        string reason,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = "runner",
                ActorCategory = AuditActorCategory.System,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason.Length > 500 ? reason[..500] : reason
            },
            cancellationToken);

    private async Task MarkGoalsExploredAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken)
    {
        var snapshot = await _graph
            .GetSnapshotAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        foreach (var goal in snapshot.Nodes.Where(node => node.Type == ExplorationNodeType.Goal))
        {
            var updated = ExplorationNode.Create(
                tenantId,
                engagementId,
                ExplorationNodeType.Goal,
                goal.Key,
                goal.Label,
                ExplorationCoverage.Explored,
                goal.Provenance,
                _clock.UtcNow);
            await _graph.UpsertNodeAsync(updated, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<RunnerCycleSummary> SummaryAsync(
        string tenantId,
        Guid engagementId,
        EngagementState state,
        RunnerCycleStatus status,
        string reason,
        int planned,
        int executed,
        int completed,
        int failed,
        CancellationToken cancellationToken)
    {
        var capturedFlows = 0;
        var proposedFindings = 0;
        try
        {
            var traffic = await _traffic
                .SearchAsync(
                    tenantId,
                    new TrafficFlowQuery(EngagementId: engagementId, Page: 1, PageSize: 20),
                    cancellationToken)
                .ConfigureAwait(false);
            capturedFlows = traffic.Total;
            proposedFindings = (await _findings
                    .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
                    .ConfigureAwait(false))
                .Count;
        }
        catch (OperationCanceledException)
        {
            // Counters are informational; a stop must still produce a bounded summary.
        }

        return new RunnerCycleSummary(
            engagementId,
            state,
            status,
            reason,
            planned,
            executed,
            completed,
            failed,
            capturedFlows,
            proposedFindings,
            _clock.UtcNow);
    }
}