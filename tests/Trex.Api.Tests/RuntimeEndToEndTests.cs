using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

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
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Governance;
using Trex.Infrastructure.Graph;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class RuntimeEndToEndTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Operator = new("operator-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);
    private static readonly string[] Required = ["host", "port"];

    [Fact]
    public async Task Planner_and_worker_run_end_to_end_with_mock_model_and_local_tool_fakes()
    {
        var tenant = $"tenant-e2e-{Guid.NewGuid():N}";
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var clock = services.GetRequiredService<IClock>();
        var audit = services.GetRequiredService<AuditService>();
        var engagements = services.GetRequiredService<IEngagementRepository>();
        var roes = services.GetRequiredService<IRoeRepository>();
        var policies = services.GetRequiredService<IActionPolicyRepository>();
        var approvals = services.GetRequiredService<IApprovalRepository>();
        var graph = services.GetRequiredService<IGraphRepository>();
        var plans = services.GetRequiredService<IPlanRepository>();
        var tools = services.GetRequiredService<IToolRegistryRepository>();
        var stop = services.GetRequiredService<IStopStateRepository>();
        var budgetPolicies = services.GetRequiredService<IBudgetPolicyRepository>();
        var budgetAccounting = services.GetRequiredService<IBudgetAccountingStore>();
        var rateLimits = services.GetRequiredService<RateLimitService>();
        var claims = services.GetRequiredService<IIntentClaimStore>();
        var registry = services.GetRequiredService<IWorkCancellationRegistry>();
        var selections = services.GetRequiredService<ILlmProviderSelectionStore>();

        var engagementService = new EngagementService(engagements, audit, clock);
        var roeService = new RoeService(roes, engagements, audit, clock);
        var policyService = new ActionPolicyService(policies, audit, clock);
        var budgetService = new BudgetService(budgetPolicies, budgetAccounting, audit, clock);
        var killSwitch = new KillSwitchService(stop, registry, audit, clock);
        var workGate = new WorkGate(killSwitch, roes, registry, clock);
        var resolver = new DelegateResolver(host => host == "app.lab.example"
            ? [IPAddress.Parse("10.0.0.5")]
            : throw new ScopeResolutionException(host, new InvalidOperationException("NXDOMAIN")));
        var scopeEvaluator = new ScopeEvaluator(
            roes, resolver, audit, clock, new ScopeEvaluationOptions());
        var actionPolicy = new ActionPolicyEvaluator(
            policies, roes, approvals, scopeEvaluator, audit, clock);
        var toolService = new ToolRegistryService(tools, audit, clock);
        var sandbox = new FakeSandbox();
        var evidence = new FakeEvidence();
        var dispatcher = new GovernedToolDispatcher(
            tools, actionPolicy, killSwitch, sandbox, evidence, audit, clock);

        var engagement = await engagementService.CreateAsync(
            tenant, "E2E local lab", Operator, "create", CancellationToken.None);
        await engagementService.TransitionAsync(
            tenant, engagement.Id, EngagementTransitionKind.SubmitForApproval, Operator, "submit");
        await engagementService.TransitionAsync(
            tenant, engagement.Id, EngagementTransitionKind.Approve, Operator, "approve");

        var roe = await roeService.CreateDraftAsync(
            tenant,
            engagement.Id,
            new RoeContent
            {
                AuthorizingParty = "Example Customer Security",
                DocumentHash = new string('a', 64),
                SignatureMetadata = "signature-id=e2e",
                ValidFromUtc = clock.UtcNow.AddHours(-1),
                ValidUntilUtc = clock.UtcNow.AddHours(2),
                TimeZoneId = "UTC",
                AllowRules = [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example")],
                DenyRules = [],
                PermittedActionClasses = [ActionClass.Passive],
                RateLimits = [RateLimit.Create("actions", 2, TimeSpan.FromMinutes(1))]
            },
            Operator,
            "roe-create");
        await roeService.ApproveAsync(tenant, engagement.Id, roe.Version, Reviewer, "roe-approve");

        await policyService.ConfigureAsync(
            tenant,
            engagement.Id,
            new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveRead] = ApprovalMode.Forbid,
                [ActionClass.ActiveIntrusive] = ApprovalMode.Forbid,
                [ActionClass.Destructive] = ApprovalMode.Forbid
            },
            Operator,
            "policy");

        await budgetService.ConfigureAsync(
            tenant,
            engagement.Id,
            engagementTokenCap: 100_000,
            engagementTurnCap: 20,
            workerTokenCap: 100_000,
            workerTurnCap: 20,
            wrapUpThresholdPercent: 10,
            actor: Operator,
            correlationId: "budget");

        var server = await toolService.RegisterServerAsync(
            tenant, "local-mcp", "http://127.0.0.1:9000/mcp", 1, true, Operator, "server");
        var tool = await toolService.RegisterToolAsync(
            tenant,
            "http.get",
            1,
            "Read a URL through the local sandbox.",
            ActionClass.Passive,
            JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new
                {
                    host = new { type = "string" },
                    port = new { type = "integer", minimum = 1, maximum = 65535 }
                },
                required = Required,
                additionalProperties = false
            }),
            server.Id,
            "http_get",
            "host",
            "port",
            true,
            Operator,
            "tool");
        await toolService.AllowToolAsync(
            tenant, engagement.Id, tool.Id, tool.Version, true, Operator, "allow");

        var authorization = await roeService.GetAuthorizationAsync(
            tenant, engagement.Id, clock.UtcNow);
        Assert.NotNull(authorization);
        await engagementService.TransitionAsync(
            tenant,
            engagement.Id,
            EngagementTransitionKind.Start,
            Operator,
            "start",
            authorization: authorization);

        var plannerResponse = JsonSerializer.Serialize(new
        {
            version = 1,
            rationale = "Read the login page.",
            intents = new[]
            {
                new
                {
                    kind = "Recon",
                    goal = "Read the login page",
                    target = new { host = "app.lab.example", port = 443 },
                    action = new { name = "http.get", @class = "Passive" },
                    rationale = "Baseline read."
                }
            },
            toolCalls = Array.Empty<object>()
        });
        var workerResponse = JsonSerializer.Serialize(new
        {
            version = 1,
            rationale = "Execute the bounded read.",
            intents = Array.Empty<object>(),
            toolCalls = new[]
            {
                new
                {
                    tool = "http.get",
                    arguments = new { host = "app.lab.example", port = 443 }
                }
            }
        });
        var mock = new DeterministicMockChatClient(
        [
            MockResponse.TextResponse(plannerResponse),
            MockResponse.TextResponse(workerResponse)
        ]);
        var llm = new LlmGateway(
            new FakeProvider(mock),
            selections,
            new LlmGatewayOptions
            {
                Profiles = new Dictionary<string, LlmProfile>
                {
                    ["default"] = new("default", ["mock"])
                },
                DefaultProfile = "default"
            });
        var budgeted = new BudgetedLlmGateway(llm, budgetService);
        var planner = new PlannerService(
            engagements, killSwitch, roes, graph, plans, tools, actionPolicy,
            rateLimits, budgeted, audit, clock);
        var worker = new WorkerService(
            claims, plans, engagements, roes, rateLimits, workGate, budgeted,
            dispatcher, tools, graph, audit, clock,
            new WorkerOptions { MaxToolCalls = 3 });

        var plan = await planner.PlanAsync(
            tenant,
            engagement.Id,
            new PlanRequest("goal-1", "Assess the login page", "graph-v1", ["prior observation"]),
            Operator,
            "plan");
        var run = await worker.RunOnceAsync(
            tenant, engagement.Id, "worker-1", Operator, "work");

        Assert.Equal(PlanStatus.Planned, plan.Status);
        Assert.Single(plan.Intents);
        Assert.Equal(IntentStatus.Completed, run.Intent!.Status);
        Assert.Equal(WorkerRunStatus.Completed, run.Status);
        Assert.Single(sandbox.Calls);
        Assert.Single(evidence.Calls);
        Assert.Equal(2, mock.Requests.Count);

        var persistedIntents = await plans.ListIntentsAsync(tenant, engagement.Id);
        Assert.Single(persistedIntents);
        Assert.Equal(IntentStatus.Completed, persistedIntents[0].Status);

        var snapshot = await graph.GetSnapshotAsync(tenant, engagement.Id);
        Assert.Single(snapshot.Assets);
        Assert.Single(snapshot.Nodes);
        Assert.Single(snapshot.Anchors);

        var auditEntries = await audit.ReadAsync(tenant, engagement.Id.ToString("D"));
        Assert.Contains(auditEntries, entry => entry.Action == "planner.plan.created");
        Assert.Contains(auditEntries, entry => entry.Action == "worker.intent.completed");
        Assert.Contains(auditEntries, entry => entry.Action == "tool.invoked");

        await using var db = services.GetRequiredService<TrexDbContext>();
        Assert.Equal(1, await db.RateLimitCounters.CountAsync());
        var usage = await budgetAccounting.GetUsageAsync(tenant, engagement.Id);
        Assert.True(usage.Single(item => item.Scope == BudgetScope.Engagement).TokensUsed > 0);
    }

    private sealed class FakeProvider(IChatClient client) : IChatClientProvider
    {
        public IReadOnlyList<string> ProviderNames => ["mock"];

        public IChatClient GetClient(string providerName) => client;
    }

    private sealed class DelegateResolver(Func<string, IReadOnlyList<IPAddress>> resolve) : IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken cancellationToken = default) =>
            Task.FromResult(resolve(host));
    }

    private sealed class FakeSandbox : IToolExecutionSandbox
    {
        public List<string> Calls { get; } = [];

        public Task<ToolExecutionResult> ExecuteAsync(
            ToolDefinition tool, JsonElement arguments, CancellationToken cancellationToken = default)
        {
            Calls.Add(tool.Name);
            return Task.FromResult(new ToolExecutionResult(false, "local fixture output", []));
        }
    }

    private sealed class FakeEvidence : IToolEvidenceCapture
    {
        public List<ToolExecutionEvidence> Calls { get; } = [];

        public Task<string> CaptureAsync(
            ToolExecutionEvidence evidence, CancellationToken cancellationToken = default)
        {
            Calls.Add(evidence);
            return Task.FromResult("evidence-e2e-1");
        }
    }
}