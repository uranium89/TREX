using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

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
using Trex.Infrastructure.Scope;
using Trex.Infrastructure.Tools;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class RuntimeEndToEndTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Operator = new("operator-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);
    private static readonly string[] Required = ["host", "port"];

    [Fact]
    public async Task Planner_and_worker_run_end_to_end_with_mock_model_and_local_lab_adapters()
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
        var scopeEvaluator = new ScopeEvaluator(
            roes, new StaticScopeResolver(), audit, clock, new ScopeEvaluationOptions());
        var actionPolicy = new ActionPolicyEvaluator(
            policies, roes, approvals, scopeEvaluator, audit, clock);
        await using var lab = await LocalMcpLab.StartAsync();
        var toolService = new ToolRegistryService(tools, audit, clock);
        var evidenceDirectory = Path.Combine(Path.GetTempPath(), $"trex-evidence-{Guid.NewGuid():N}");
        var sandbox = new DiagnosticSandbox(
            new McpToolSandbox(tools, new HttpMcpClient(new HttpClient())));
        var evidence = new LocalFileToolEvidenceCapture(new LocalEvidenceOptions { Directory = evidenceDirectory });
        var dispatcher = new GovernedToolDispatcher(
            tools, actionPolicy, approvals, roes, rateLimits, killSwitch, sandbox, evidence, audit, clock);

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
                AllowRules = [ScopeRule.Create(ScopeListKind.Allow, "localhost")],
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
            tenant, "local-mcp", lab.Endpoint, 1, true, Operator, "server");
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
                    target = new { host = "localhost", port = 443 },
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
                    arguments = new { host = "localhost", port = 443 }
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
            claims, plans, engagements, roes, workGate, budgeted,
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
        var auditForFailure = await audit.ReadAsync(tenant, engagement.Id.ToString("D"));
        var detail = string.Join(" | ", run.ToolResults.Select(result => $"{result.Outcome}: {result.Reason}"))
            + " || " + string.Join(" | ", run.Observations.Select(node => node.Label))
            + " || " + string.Join(" | ", auditForFailure
                .Where(entry => entry.Action is "tool.failed" or "tool.dispatch.denied")
                .Select(entry => entry.Reason))
            + " || " + (sandbox.LastError?.ToString() ?? "no sandbox error");
        Assert.True(run.Status == WorkerRunStatus.Completed, $"{run.Reason} :: {detail}");
        Assert.True(run.Intent!.Status == IntentStatus.Completed, run.Reason);
        Assert.Equal(1, lab.Calls);
        Assert.Equal(2, mock.Requests.Count);

        var persistedIntents = await plans.ListIntentsAsync(tenant, engagement.Id);
        Assert.Single(persistedIntents);
        Assert.Equal(IntentStatus.Completed, persistedIntents[0].Status);

        var snapshot = await graph.GetSnapshotAsync(tenant, engagement.Id);
        Assert.Single(snapshot.Assets);
        Assert.Single(snapshot.Nodes);
        var anchor = Assert.Single(snapshot.Anchors);
        Assert.NotNull(anchor.EvidenceReference);
        Assert.StartsWith("local-file:", anchor.EvidenceReference, StringComparison.Ordinal);
        Assert.True(File.Exists(anchor.EvidenceReference["local-file:".Length..]));

        var auditEntries = await audit.ReadAsync(tenant, engagement.Id.ToString("D"));
        Assert.Contains(auditEntries, entry => entry.Action == "planner.plan.created");
        Assert.Contains(auditEntries, entry => entry.Action == "worker.intent.completed");
        Assert.Contains(auditEntries, entry => entry.Action == "tool.invoked");

        await using var db = services.GetRequiredService<TrexDbContext>();
        Assert.Equal(
            1,
            await db.RateLimitCounters.CountAsync(counter => counter.TenantId == tenant));
        var usage = await budgetAccounting.GetUsageAsync(tenant, engagement.Id);
        Assert.True(usage.Single(item => item.Scope == BudgetScope.Engagement).TokensUsed > 0);
    }

    private sealed class FakeProvider(IChatClient client) : IChatClientProvider
    {
        public IReadOnlyList<string> ProviderNames => ["mock"];

        public IChatClient GetClient(string providerName) => client;
    }

    private sealed class DiagnosticSandbox(IToolExecutionSandbox inner) : IToolExecutionSandbox
    {
        public Exception? LastError { get; private set; }

        public async Task<ToolExecutionResult> ExecuteAsync(
            ToolDefinition tool, JsonElement arguments, CancellationToken cancellationToken = default)
        {
            try
            {
                return await inner.ExecuteAsync(tool, arguments, cancellationToken);
            }
            catch (Exception exception)
            {
                LastError = exception;
                throw;
            }
        }
    }

    private sealed class LocalMcpLab : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private LocalMcpLab(WebApplication app, string endpoint)
        {
            _app = app;
            Endpoint = endpoint;
        }

        public string Endpoint { get; }

        public int Calls { get; private set; }

        public static async Task<LocalMcpLab> StartAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            var app = builder.Build();
            LocalMcpLab? lab = null;
            app.MapPost("/mcp", async (HttpContext context) =>
            {
                using var document = await JsonDocument.ParseAsync(context.Request.Body);
                var root = document.RootElement;
                var id = root.TryGetProperty("id", out var idElement) ? idElement.GetString() : "0";
                var method = root.GetProperty("method").GetString();

                if (method == "tools/list")
                {
                    return Results.Json(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new
                        {
                            tools = new[]
                            {
                                new
                                {
                                    name = "http_get",
                                    description = "Local lab HTTP fixture.",
                                    inputSchema = new
                                    {
                                        type = "object",
                                        properties = new
                                        {
                                            host = new { type = "string" },
                                            port = new { type = "integer" }
                                        },
                                        required = Required,
                                        additionalProperties = false
                                    }
                                }
                            }
                        }
                    });
                }

                if (method == "tools/call")
                {
                    lab!.Calls++;
                    return Results.Json(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new
                        {
                            isError = false,
                            content = new[] { new { type = "text", text = "local lab fixture output" } }
                        }
                    });
                }

                return Results.Json(new { jsonrpc = "2.0", id, error = new { code = -32601, message = "unknown method" } });
            });

            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses.Single();
            lab = new LocalMcpLab(app, $"{address.TrimEnd('/')}/mcp");
            return lab;
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed class StaticScopeResolver : Trex.Application.Scope.IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("93.184.216.34")]);
    }
}