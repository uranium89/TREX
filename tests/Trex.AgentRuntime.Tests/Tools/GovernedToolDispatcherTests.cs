using System.Net;
using System.Text.Json;

using Trex.AgentRuntime.Tests.Support;
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Llm;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;
using Trex.Domain.Tools;

namespace Trex.AgentRuntime.Tests.Tools;

public sealed class GovernedToolDispatcherTests
{
    private static readonly string[] RequiredFields = ["host", "port"];

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);

    [Fact]
    public async Task Allowed_tool_runs_through_sandbox_and_evidence()
    {
        var harness = await CreateHarnessAsync();
        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Allowed, result.Outcome);
        Assert.Equal(1, harness.Sandbox.Calls);
        Assert.Equal(1, harness.Evidence.Calls);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "tool.invoked");
    }

    [Fact]
    public async Task Unknown_tool_is_denied_without_reaching_the_sandbox()
    {
        var harness = await CreateHarnessAsync();

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "missing.tool", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Denied, result.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);
    }

    [Fact]
    public async Task Not_allowlisted_tool_is_denied_without_reaching_the_sandbox()
    {
        var harness = await CreateHarnessAsync(allowlisted: false);

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Denied, result.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);
    }

    [Fact]
    public async Task Invalid_arguments_are_denied_without_reaching_the_sandbox()
    {
        var harness = await CreateHarnessAsync();

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get",
            JsonSerializer.SerializeToElement(new { host = "app.lab.example" }), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Denied, result.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);
    }

    [Fact]
    public async Task Out_of_scope_target_is_denied_without_reaching_the_sandbox()
    {
        var harness = await CreateHarnessAsync();

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get",
            JsonSerializer.SerializeToElement(new { host = "10.0.0.99", port = 443 }), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Denied, result.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);
    }

    [Fact]
    public async Task Exhausted_rate_limit_denies_without_sandbox()
    {
        var harness = await CreateHarnessAsync(rateAllowed: false);

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Denied, result.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);
        Assert.Contains("Rate limit", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_state_denies_dispatch()
    {
        var harness = await CreateHarnessAsync();
        await harness.KillSwitch.StopEngagementAsync(
            "tenant-a", EngagementId, Actor, "operator stop", "corr-stop");

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Denied, result.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);
    }

    [Fact]
    public async Task Approval_required_blocks_execution_until_approved()
    {
        var harness = await CreateHarnessAsync(passiveMode: ApprovalMode.RequireApproval);

        var require = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr-1");
        Assert.Equal(ToolDispatchOutcome.RequireApproval, require.Outcome);
        Assert.Equal(0, harness.Sandbox.Calls);

        var approval = ApprovalRequest.Create(
            "tenant-a", EngagementId, "http.get", ActionClass.Passive,
            "app.lab.example", 443, Actor.Id, "Read the page.", Now, Now.AddMinutes(10));
        approval.Approve(Reviewer.Id, Reviewer.Category, Now, "ok");
        await harness.Approvals.AddAsync(approval);

        var allowed = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr-2", approval.Id);

        Assert.Equal(ToolDispatchOutcome.Allowed, allowed.Outcome);
        Assert.Equal(1, harness.Sandbox.Calls);
    }

    [Fact]
    public async Task Transient_throttling_responses_are_retried_within_the_bound()
    {
        var harness = await CreateHarnessAsync();
        harness.Sandbox.Results.Enqueue(new ToolExecutionResult(false, "throttled", [], 429));
        harness.Sandbox.Results.Enqueue(new ToolExecutionResult(false, "throttled", [], 503));

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Allowed, result.Outcome);
        Assert.Equal(3, harness.Sandbox.Calls);
        Assert.Equal(2, harness.Audit.Entries.Count(entry => entry.Action == "tool.retry"));
    }

    [Fact]
    public async Task Persistent_throttling_stops_after_the_attempt_bound()
    {
        var harness = await CreateHarnessAsync();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            harness.Sandbox.Results.Enqueue(new ToolExecutionResult(true, "throttled", [], 429));
        }

        var result = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");

        Assert.Equal(ToolDispatchOutcome.Failed, result.Outcome);
        Assert.Equal(3, harness.Sandbox.Calls);
        Assert.Equal(2, harness.Audit.Entries.Count(entry => entry.Action == "tool.retry"));
    }

    [Fact]
    public async Task Sandbox_or_evidence_failure_is_surfaced_and_audited()
    {
        var harness = await CreateHarnessAsync();
        harness.Sandbox.Fail = true;

        var failed = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr");
        Assert.Equal(ToolDispatchOutcome.Failed, failed.Outcome);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "tool.failed");

        harness.Sandbox.Fail = false;
        harness.Evidence.Fail = true;
        var evidenceFailed = await harness.Dispatcher.InvokeAsync(
            "tenant-a", EngagementId, "http.get", Arguments(), Actor, "corr-2");
        Assert.Equal(ToolDispatchOutcome.Failed, evidenceFailed.Outcome);
        Assert.Equal(2, harness.Sandbox.Calls);
    }

    private static async Task<Harness> CreateHarnessAsync(
        bool allowlisted = true,
        ApprovalMode passiveMode = ApprovalMode.AutoAllow,
        bool rateAllowed = true)
    {
        var audit = new CapturingAuditLog();
        var auditService = new AuditService(audit, new FixedClock());
        var engagementId = EngagementId;
        var roe = ApprovedRoe(engagementId);
        var roeRepository = new FakeRoeRepository(roe);
        var policyRepository = new FakePolicyRepository(ActionPolicy.Create(
            "tenant-a", engagementId,
            new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = passiveMode,
                [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
                [ActionClass.Destructive] = ApprovalMode.RequireApproval
            },
            Now, "human-1"));
        var approvals = new FakeApprovalRepository();
        var resolver = new DelegateResolver(host => host == "app.lab.example"
            ? [IPAddress.Parse("93.184.216.34")]
            : throw new ScopeResolutionException(host, new InvalidOperationException("NXDOMAIN")));
        var scopeEvaluator = new ScopeEvaluator(
            roeRepository, resolver, auditService, new FixedClock(), new ScopeEvaluationOptions());
        var actionPolicy = new ActionPolicyEvaluator(
            policyRepository, roeRepository, approvals, scopeEvaluator, auditService, new FixedClock());
        var stopRepository = new FakeStopStateRepository();
        var killSwitch = new KillSwitchService(
            stopRepository, new InMemoryWorkCancellationRegistry(), auditService, new FixedClock());
        var tools = new FakeToolRepository();
        var server = McpServerDefinition.Create(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, true, "human-1", Now);
        await tools.AddServerAsync(server);
        var tool = ToolDefinition.Create(
            "tenant-a", "http.get", 1, "Read a URL.", ActionClass.Passive,
            Schema(), server.Id, "http_get", "host", "port", true, "human-1", Now);
        await tools.AddToolAsync(tool);
        if (allowlisted)
        {
            await tools.UpsertAllowlistAsync(EngagementToolAllowlist.Create(
                "tenant-a", engagementId, tool.Id, tool.Version, true, "human-1", Now));
        }

        var sandbox = new FakeSandbox();
        var evidence = new FakeEvidence();
        var dispatcher = new GovernedToolDispatcher(
            tools,
            actionPolicy,
            approvals,
            roeRepository,
            new RateLimitService(new TestRateLimitStore(rateAllowed)),
            killSwitch,
            sandbox,
            evidence,
            auditService,
            new FixedClock());
        return new Harness(dispatcher, killSwitch, approvals, sandbox, evidence, audit);
    }

    private static JsonElement Arguments() =>
        JsonSerializer.SerializeToElement(new { host = "app.lab.example", port = 443 });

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

    private static RulesOfEngagement ApprovedRoe(Guid engagementId)
    {
        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a", engagementId, 1, null, "Example Customer", new string('a', 64),
            "signature-id=123", Now.AddHours(-1), Now.AddHours(2), "UTC",
            [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example")], [],
            [ActionClass.Passive, ActionClass.ActiveRead, ActionClass.Destructive],
            [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1", Now, Guid.NewGuid());
        roe.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr");
        return roe;
    }

    private sealed record Harness(
        GovernedToolDispatcher Dispatcher,
        KillSwitchService KillSwitch,
        FakeApprovalRepository Approvals,
        FakeSandbox Sandbox,
        FakeEvidence Evidence,
        CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class DelegateResolver(Func<string, IReadOnlyList<IPAddress>> resolve) : IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken cancellationToken = default) =>
            Task.FromResult(resolve(host));
    }

    private sealed class FakeRoeRepository(RulesOfEngagement roe) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version, CancellationToken cancellationToken = default) =>
            Task.FromResult(roe.TenantId == tenantId && roe.EngagementId == engagementId ? roe : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            FindAsync(tenantId, engagementId, roe.Version, cancellationToken);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(roe.TenantId == tenantId && roe.EngagementId == engagementId
                && roe.Status == RoeStatus.Approved ? roe : null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([roe]);

        public Task AddAsync(RulesOfEngagement item, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement item, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakePolicyRepository(ActionPolicy policy) : IActionPolicyRepository
    {
        public Task<ActionPolicy?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(policy.TenantId == tenantId && policy.EngagementId == engagementId ? policy : null);

        public Task AddAsync(ActionPolicy item, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            ActionPolicy item, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeApprovalRepository : IApprovalRepository
    {
        private readonly Dictionary<Guid, ApprovalRequest> _items = [];

        public Task<ApprovalRequest?> FindAsync(
            string tenantId, Guid approvalId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.GetValueOrDefault(approvalId));

        public Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>([]);

        public Task<int> CountPendingAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values.Count(item => item.TenantId == tenantId
                && item.Status == ApprovalStatus.Pending));

        public Task<ApprovalRequest?> FindApprovedForActionAsync(
            string tenantId,
            Guid engagementId,
            string actionName,
            ActionClass actionClass,
            string targetHost,
            int targetPort,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values.FirstOrDefault(approval =>
                approval.TenantId == tenantId
                && approval.EngagementId == engagementId
                && approval.ActionName == actionName
                && approval.ActionClass == actionClass
                && approval.TargetHost == targetHost
                && approval.TargetPort == targetPort
                && approval.IsUsableAt(now)));

        public Task AddAsync(ApprovalRequest approval, CancellationToken cancellationToken = default)
        {
            _items[approval.Id] = approval;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            ApprovalRequest approval, long expectedRevision, CancellationToken cancellationToken = default)
        {
            _items[approval.Id] = approval;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeStopStateRepository : IStopStateRepository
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

    private sealed class FakeToolRepository : IToolRegistryRepository
    {
        private readonly Dictionary<(string, Guid), McpServerDefinition> _servers = [];
        private readonly Dictionary<(string, Guid), ToolDefinition> _tools = [];
        private readonly Dictionary<(string, Guid, Guid), EngagementToolAllowlist> _allowlists = [];

        public Task<McpServerDefinition?> FindServerAsync(
            string tenantId, Guid serverId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_servers.GetValueOrDefault((tenantId, serverId)));

        public Task<McpServerDefinition?> FindLatestServerAsync(
            string tenantId, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_servers.Values.Where(item => item.TenantId == tenantId && item.Name == name)
                .OrderByDescending(item => item.Version).FirstOrDefault());

        public Task<IReadOnlyList<McpServerDefinition>> ListServersAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<McpServerDefinition>>(
                _servers.Values.Where(item => item.TenantId == tenantId).ToArray());

        public Task AddServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default)
        {
            _servers[(server.TenantId, server.Id)] = server;
            return Task.CompletedTask;
        }

        public Task SaveServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default)
        {
            _servers[(server.TenantId, server.Id)] = server;
            return Task.CompletedTask;
        }

        public Task<ToolDefinition?> FindToolAsync(
            string tenantId, Guid toolId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tools.GetValueOrDefault((tenantId, toolId)));

        public Task<ToolDefinition?> FindLatestToolAsync(
            string tenantId, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tools.Values.Where(item => item.TenantId == tenantId && item.Name == name)
                .OrderByDescending(item => item.Version).FirstOrDefault());

        public Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ToolDefinition>>(
                _tools.Values.Where(item => item.TenantId == tenantId).ToArray());

        public Task AddToolAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            _tools[(tool.TenantId, tool.Id)] = tool;
            return Task.CompletedTask;
        }

        public Task<EngagementToolAllowlist?> FindAllowlistAsync(
            string tenantId, Guid engagementId, Guid toolId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_allowlists.GetValueOrDefault((tenantId, engagementId, toolId)));

        public Task<IReadOnlyList<EngagementToolAllowlist>> ListAllowlistAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EngagementToolAllowlist>>(
                _allowlists.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray());

        public Task UpsertAllowlistAsync(
            EngagementToolAllowlist allowlist, CancellationToken cancellationToken = default)
        {
            _allowlists[(allowlist.TenantId, allowlist.EngagementId, allowlist.ToolId)] = allowlist;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSandbox : IToolExecutionSandbox
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public Queue<ToolExecutionResult> Results { get; } = new();

        public Task<ToolExecutionResult> ExecuteAsync(
            ToolDefinition tool, JsonElement arguments, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Fail)
            {
                throw new InvalidOperationException("sandbox failed");
            }

            return Task.FromResult(
                Results.Count > 0
                    ? Results.Dequeue()
                    : new ToolExecutionResult(false, "ok", []));
        }
    }

    private sealed class FakeEvidence : IToolEvidenceCapture
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }

        public Task<ToolEvidenceCaptureResult> CaptureAsync(
            ToolExecutionEvidence evidence, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Fail
                ? throw new InvalidOperationException("evidence failed")
                : Task.FromResult(new ToolEvidenceCaptureResult(
                    "evidence-1", Complete: true, Truncated: false, Redacted: false,
                    "Evidence captured completely."));
        }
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