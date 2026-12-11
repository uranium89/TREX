using System.Net;
using System.Text.Json;

using Microsoft.Extensions.AI;

using Trex.AgentRuntime.Tests.Support;
using Trex.Application.Agent;
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Graph;
using Trex.Application.Llm;
using Trex.Application.Llm.Testing;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Agent;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Graph;
using Trex.Domain.Llm;
using Trex.Domain.Scope;
using Trex.Domain.Tools;

namespace Trex.AgentRuntime.Tests.Agent;

public sealed class WorkerServiceTests
{
    private static readonly string[] RequiredFields = ["host", "port"];
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
    private static readonly ActorContext Actor = new("worker-actor", AuditActorCategory.Human);

    [Fact]
    public async Task Worker_claims_executes_and_records_a_typed_observation()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Allowed);

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.Completed, result.Status);
        Assert.Equal(IntentStatus.Completed, result.Intent!.Status);
        Assert.Single(harness.Dispatcher.Calls);
        Assert.Single(harness.Graph.Nodes);
        Assert.Single(harness.Graph.Assets);
        Assert.Single(harness.Graph.Anchors);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "worker.intent.completed");
    }

    [Fact]
    public async Task Tool_failure_fails_the_intent_and_records_unknown_coverage()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Failed);

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.Failed, result.Status);
        Assert.Equal(IntentStatus.Failed, result.Intent!.Status);
        Assert.Equal(ExplorationCoverage.Unknown, Assert.Single(harness.Graph.Nodes).Coverage);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "worker.intent.failed");
    }

    [Fact]
    public async Task Approval_required_stops_without_executing()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.RequireApproval);

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.ApprovalRequired, result.Status);
        Assert.Equal(IntentStatus.Pending, result.Intent!.Status);
        Assert.Single(harness.Dispatcher.Calls);
    }

    [Fact]
    public async Task Budget_exhaustion_fails_before_tool_dispatch()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Allowed, allowBudget: false);

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.BudgetExhausted, result.Status);
        Assert.Empty(harness.Dispatcher.Calls);
        Assert.Equal(IntentStatus.Failed, harness.Claims.Intent!.Status);
    }

    [Fact]
    public async Task Stop_blocks_claiming_work()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Allowed);
        await harness.KillSwitch.StopEngagementAsync(
            "tenant-a", EngagementId, Actor, "operator stop", "corr-stop");

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.Blocked, result.Status);
        Assert.Equal(IntentStatus.Pending, harness.Claims.Intent!.Status);
        Assert.Empty(harness.Dispatcher.Calls);
    }

    [Fact]
    public async Task Budget_wrap_up_skips_new_tool_dispatch()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Allowed, wrapUp: true);

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.Completed, result.Status);
        Assert.Empty(harness.Dispatcher.Calls);
        Assert.Contains(harness.Graph.Nodes, node => node.Label.Contains("Budget near cap", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Approval_requeue_allows_a_subsequent_worker_run_to_resume()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.RequireApproval);

        var first = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr-1");
        Assert.Equal(WorkerRunStatus.ApprovalRequired, first.Status);
        Assert.Equal(IntentStatus.Pending, harness.Claims.Intent!.Status);

        harness.Dispatcher.Outcome = ToolDispatchOutcome.Allowed;
        var resumed = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr-2");

        Console.WriteLine($"DIAG status={resumed.Status}; intent={harness.Claims.Intent.Status}; attempts={harness.Claims.ClaimNextAttempts}; last={harness.Claims.LastClaimStatus}; reason={resumed.Reason}; dispatcherCalls={harness.Dispatcher.Calls.Count}");
        Assert.True(resumed.Status == WorkerRunStatus.Completed, $"status={resumed.Status}; intent={harness.Claims.Intent.Status}; attempts={harness.Claims.ClaimNextAttempts}; last={harness.Claims.LastClaimStatus}; reason={resumed.Reason}");
        Assert.Equal(IntentStatus.Completed, harness.Claims.Intent.Status);
        Assert.Equal(2, harness.Dispatcher.Calls.Count);
    }

    [Fact]
    public async Task Paused_or_terminal_engagement_fails_after_claim()
    {
        var harness = await CreateHarnessAsync(
            ToolDispatchOutcome.Allowed, engagementState: EngagementState.Paused);

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr");

        Assert.Equal(WorkerRunStatus.Blocked, result.Status);
        Assert.Equal(IntentStatus.Failed, harness.Claims.Intent!.Status);
        Assert.Empty(harness.Dispatcher.Calls);
    }

    [Fact]
    public async Task Stale_running_claim_is_recovered_for_retry()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Allowed);
        harness.Claims.Intent!.Claim("worker-old", Now.AddHours(-1));

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-new", Actor, "corr");

        Assert.Equal(WorkerRunStatus.Completed, result.Status);
        Assert.Equal("worker-new", harness.Claims.Intent.ClaimedBy);
        Assert.Equal(2, harness.Claims.Intent.Attempts);
    }

    [Fact]
    public async Task Cancellation_is_reported_without_executing_tools()
    {
        var harness = await CreateHarnessAsync(ToolDispatchOutcome.Allowed);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await harness.Worker.RunOnceAsync(
            "tenant-a", EngagementId, "worker-1", Actor, "corr", cancellation.Token);

        Assert.Equal(WorkerRunStatus.Cancelled, result.Status);
        Assert.Empty(harness.Dispatcher.Calls);
    }

    private static async Task<Harness> CreateHarnessAsync(
        ToolDispatchOutcome outcome,
        bool allowBudget = true,
        EngagementState engagementState = EngagementState.Running,
        bool wrapUp = false)
    {
        var audit = new CapturingAuditLog();
        var auditService = new AuditService(audit, new FixedClock());
        var engagement = Engagement.Rehydrate(
            "tenant-a", EngagementId, "lab", engagementState, Now, Now, "human-1", 0);
        var engagementRepository = new FakeEngagementRepository(engagement);
        var roe = ApprovedRoe();
        var roeRepository = new FakeRoeRepository(roe);
        var stopRepository = new FakeStopRepository();
        var killSwitch = new KillSwitchService(
            stopRepository, new InMemoryWorkCancellationRegistry(), auditService, new FixedClock());
        var workGate = new WorkGate(
            killSwitch, roeRepository, new InMemoryWorkCancellationRegistry(), new FixedClock());
        var claims = new FakeClaimStore(NewIntent());
        var plans = new FakePlanRepository();
        var graph = new FakeGraphRepository();
        var tools = new FakeToolRegistry();
        var registry = new FakeToolRegistry();
        var tool = ToolDefinition.Create(
            "tenant-a", "http.get", 1, "Read", ActionClass.Passive,
            Schema(), Guid.NewGuid(), "http_get", "host", "port", true, "human-1", Now);
        await registry.AddToolAsync(tool);
        await tools.AddToolAsync(tool);
        var dispatcher = new FakeDispatcher(outcome);
        var mock = new DeterministicMockChatClient(
        [
            MockResponse.TextResponse(Proposal()),
            MockResponse.TextResponse(Proposal())
        ]);
        var llm = new LlmGateway(
            new FakeProvider(new FakeChatClient(mock)),
            new MemorySelectionStore(),
            new LlmGatewayOptions
            {
                Profiles = new Dictionary<string, LlmProfile> { ["default"] = new("default", ["mock"]) },
                DefaultProfile = "default"
            });
        var policy = BudgetPolicy.Create(
            "tenant-a", EngagementId, 100_000, 100, 100_000, 100, 10, Now, "human-1");
        var budget = new BudgetService(
            new FakeBudgetPolicyRepository(policy),
            new FakeBudgetAccounting(allowBudget, wrapUp),
            auditService,
            new FixedClock());
        var worker = new WorkerService(
            claims,
            plans,
            engagementRepository,
            roeRepository,
            workGate,
            new BudgetedLlmGateway(llm, budget),
            dispatcher,
            registry,
            graph,
            auditService,
            new FixedClock(),
            new WorkerOptions { MaxToolCalls = 3, StaleClaimAfter = TimeSpan.FromMinutes(5) });
        return new Harness(worker, claims, graph, dispatcher, killSwitch, audit);
    }

    private static Intent NewIntent()
    {
        var plan = Plan.Create(
            "tenant-a", EngagementId, "plan-key", "Assess", "graph-v1", "R", "mock", Now);
        return Intent.Create(
            "tenant-a", EngagementId, plan.Id, IntentKind.Recon, "Read login",
            "app.lab.example", 443, "http.get", ActionClass.Passive,
            "Read.", IntentPolicyOutcome.Allow, Now);
    }

    private static string Proposal() =>
        """{ "version":1, "rationale":"Read the login page.", "intents":[], "toolCalls":[] }""";

    private static RulesOfEngagement ApprovedRoe()
    {
        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a", EngagementId, 1, null, "Example", new string('a', 64),
            "signature-id=123", Now.AddHours(-1), Now.AddHours(2), "UTC",
            [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example")], [],
            [ActionClass.Passive, ActionClass.ActiveRead, ActionClass.Destructive],
            [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1", Now, Guid.NewGuid());
        roe.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr");
        return roe;
    }

    private static JsonElement Schema() => JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            host = new { type = "string" },
            port = new { type = "integer", minimum = 1, maximum = 65535 }
        },
        required = RequiredFields,
        additionalProperties = false
    });

    private sealed record Harness(
        WorkerService Worker,
        FakeClaimStore Claims,
        FakeGraphRepository Graph,
        FakeDispatcher Dispatcher,
        KillSwitchService KillSwitch,
        CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeClaimStore(Intent intent) : IIntentClaimStore
    {
        public int ClaimNextAttempts { get; private set; }

        public IntentStatus LastClaimStatus { get; private set; }

        public Intent Intent => intent;

        public Task<Intent?> ClaimAsync(
            string tenantId, Guid engagementId, Guid intentId, string workerId,
            DateTimeOffset claimedAtUtc, CancellationToken cancellationToken = default)
        {
            if (intent.Id != intentId || intent.Status != IntentStatus.Pending)
            {
                return Task.FromResult<Intent?>(null);
            }

            intent.Claim(workerId, claimedAtUtc);
            return Task.FromResult<Intent?>(intent);
        }

        public Task<Intent?> ClaimNextAsync(
            string tenantId, Guid engagementId, string workerId,
            DateTimeOffset claimedAtUtc, CancellationToken cancellationToken = default)
        {
            ClaimNextAttempts++;
            LastClaimStatus = intent.Status;
            if (intent.Status != IntentStatus.Pending)
            {
                return Task.FromResult<Intent?>(null);
            }

            intent.Claim(workerId, claimedAtUtc);
            return Task.FromResult<Intent?>(intent);
        }

        public Task<int> RecoverStaleAsync(
            string tenantId, Guid engagementId, DateTimeOffset claimedBeforeUtc,
            int maxAttempts, DateTimeOffset recoveredAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (intent.Status == IntentStatus.Running
                && intent.ClaimedAtUtc < claimedBeforeUtc
                && intent.Attempts < maxAttempts)
            {
                intent.Requeue(recoveredAtUtc);
                return Task.FromResult(1);
            }

            return Task.FromResult(0);
        }
    }

    private sealed class FakePlanRepository : IPlanRepository
    {
        private readonly Dictionary<Guid, Intent> _intents = [];

        public Task<Plan?> FindByKeyAsync(
            string tenantId, Guid engagementId, string planKey,
            CancellationToken cancellationToken = default) => Task.FromResult<Plan?>(null);

        public Task<Plan> SaveAsync(
            Plan plan, IReadOnlyList<Intent> intents, CancellationToken cancellationToken = default)
        {
            foreach (var intent in intents)
            {
                _intents[intent.Id] = intent;
            }

            return Task.FromResult(plan);
        }

        public Task<IReadOnlyList<Intent>> ListIntentsAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Intent>>(_intents.Values.ToArray());

        public Task<Intent?> FindIntentAsync(
            string tenantId, Guid engagementId, Guid intentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_intents.GetValueOrDefault(intentId));

        public Task SaveIntentAsync(
            Intent intent, long expectedRevision, CancellationToken cancellationToken = default)
        {
            _intents[intent.Id] = intent;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEngagementRepository(Engagement engagement) : IEngagementRepository
    {
        public Task<Engagement?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Engagement?>(engagement.Id == engagementId ? engagement : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>([engagement]);

        public Task AddAsync(Engagement item, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            Engagement item, long expectedVersion, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRoeRepository(RulesOfEngagement roe) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([roe]);

        public Task AddAsync(RulesOfEngagement item, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement item, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeStopRepository : IStopStateRepository
    {
        private readonly Dictionary<(string, StopScope, Guid), StopState> _items = [];

        public Task<StopState?> FindAsync(
            string tenantId, StopScope scope, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.GetValueOrDefault((tenantId, scope, engagementId)));

        public Task AddAsync(StopState state, CancellationToken cancellationToken = default)
        {
            _items[(state.TenantId, state.Scope, state.EngagementId)] = state;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            StopState state, long expectedRevision, CancellationToken cancellationToken = default)
        {
            _items[(state.TenantId, state.Scope, state.EngagementId)] = state;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeToolRegistry : IToolRegistryRepository
    {
        private readonly Dictionary<(string, Guid), ToolDefinition> _tools = [];

        public Task<McpServerDefinition?> FindServerAsync(
            string tenantId, Guid serverId, CancellationToken cancellationToken = default) =>
            Task.FromResult<McpServerDefinition?>(null);

        public Task<McpServerDefinition?> FindLatestServerAsync(
            string tenantId, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<McpServerDefinition?>(null);

        public Task<IReadOnlyList<McpServerDefinition>> ListServersAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<McpServerDefinition>>([]);

        public Task AddServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SaveServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<ToolDefinition?> FindToolAsync(
            string tenantId, Guid toolId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tools.GetValueOrDefault((tenantId, toolId)));

        public Task<ToolDefinition?> FindLatestToolAsync(
            string tenantId, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tools.Values.FirstOrDefault(item => item.TenantId == tenantId && item.Name == name));

        public Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ToolDefinition>>(_tools.Values.ToArray());

        public Task AddToolAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            _tools[(tool.TenantId, tool.Id)] = tool;
            return Task.CompletedTask;
        }

        public Task<EngagementToolAllowlist?> FindAllowlistAsync(
            string tenantId, Guid engagementId, Guid toolId,
            CancellationToken cancellationToken = default) => Task.FromResult<EngagementToolAllowlist?>(null);

        public Task<IReadOnlyList<EngagementToolAllowlist>> ListAllowlistAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EngagementToolAllowlist>>([]);

        public Task UpsertAllowlistAsync(
            EngagementToolAllowlist allowlist, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeDispatcher(ToolDispatchOutcome outcome) : IGovernedToolDispatcher
    {
        public ToolDispatchOutcome Outcome { get; set; } = outcome;

        public List<string> Calls { get; } = [];

        public Task<ToolDispatchResult> InvokeAsync(
            string tenantId, Guid engagementId, string toolName, JsonElement arguments,
            ActorContext actor, string correlationId, Guid? approvalId = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(toolName);
            var execution = Outcome == ToolDispatchOutcome.Allowed
                ? new ToolExecutionResult(false, "ok", ["evidence-1"])
                : null;
            return Task.FromResult(new ToolDispatchResult(
                Outcome,
                Outcome.ToString(),
                toolName,
                1,
                null,
                execution));
        }
    }

    private sealed class FakeGraphRepository : IGraphRepository
    {
        public List<Asset> Assets { get; } = [];
        public List<ExplorationNode> Nodes { get; } = [];
        public List<ExplorationAnchor> Anchors { get; } = [];

        public Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default)
        {
            Assets.Add(asset);
            return Task.FromResult(asset);
        }

        public Task<AssetEdge> AddAssetEdgeAsync(AssetEdge edge, CancellationToken cancellationToken = default) =>
            Task.FromResult(edge);

        public Task<ExplorationNode> UpsertNodeAsync(
            ExplorationNode node, CancellationToken cancellationToken = default)
        {
            Nodes.Add(node);
            return Task.FromResult(node);
        }

        public Task<ExplorationEdge> AddExplorationEdgeAsync(
            ExplorationEdge edge, CancellationToken cancellationToken = default) => Task.FromResult(edge);

        public Task<ExplorationAnchor> AddAnchorAsync(
            ExplorationAnchor anchor, CancellationToken cancellationToken = default)
        {
            Anchors.Add(anchor);
            return Task.FromResult(anchor);
        }

        public Task<GraphSnapshot> GetSnapshotAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GraphSnapshot(Assets, [], Nodes, [], Anchors));
    }

    private sealed class FakeBudgetPolicyRepository(BudgetPolicy policy) : IBudgetPolicyRepository
    {
        public Task<BudgetPolicy?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BudgetPolicy?>(policy);

        public Task AddAsync(BudgetPolicy item, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SaveAsync(
            BudgetPolicy item, long expectedRevision, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeBudgetAccounting(bool allow, bool wrapUp) : IBudgetAccountingStore
    {
        public Task<BudgetReservation?> TryReserveAsync(
            BudgetPolicy policy, string tenantId, Guid engagementId, string workerId,
            string intentId, long estimatedTokens, DateTimeOffset reservedAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (!allow)
            {
                return Task.FromResult<BudgetReservation?>(null);
            }

            return Task.FromResult<BudgetReservation?>(new BudgetReservation(
                Guid.NewGuid(), tenantId, engagementId, workerId, intentId, estimatedTokens,
                reservedAtUtc,
                new BudgetUsage(
                    BudgetScope.Engagement, string.Empty, 100_000, 100,
                    wrapUp ? 99_999 : estimatedTokens, wrapUp ? 99 : 1),
                new BudgetUsage(
                    BudgetScope.Worker, workerId, 100_000, 100,
                    wrapUp ? 99_999 : estimatedTokens, wrapUp ? 99 : 1)));
        }

        public Task ReconcileAsync(
            string tenantId, Guid reservationId, long actualTokens, bool isEstimated,
            DateTimeOffset reconciledAtUtc, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<BudgetUsage>> GetUsageAsync(
            string tenantId, Guid engagementId, string? workerId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BudgetUsage>>([]);
    }

    private sealed class FakeProvider(IChatClient client) : IChatClientProvider
    {
        public IReadOnlyList<string> ProviderNames => ["mock"];

        public IChatClient GetClient(string providerName) => client;
    }

    private sealed class FakeChatClient(IChatClient inner) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            inner.GetResponseAsync(messages, options, cancellationToken);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            inner.GetStreamingResponseAsync(messages, options, cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() => inner.Dispose();
    }

    private sealed class MemorySelectionStore : ILlmProviderSelectionStore
    {
        public Task<string?> FindAsync(
            string tenantId, Guid engagementId, string intentId,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task SetAsync(
            string tenantId, Guid engagementId, string intentId, string provider,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId, Entries.Count, draft.EngagementId, draft.ActorId, draft.ActorCategory,
                draft.Action, draft.OccurredAtUtc, draft.CorrelationId, draft.Outcome,
                draft.Reason, AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}