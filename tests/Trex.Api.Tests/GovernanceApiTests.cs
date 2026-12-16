using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Domain.Agent;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Graph;
using Trex.Domain.Scope;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class GovernanceApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Full_governance_flow_from_draft_to_abort_is_audited()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);

        var engagement = await CreateEngagementAsync(creator, "Customer web app");
        Assert.Equal(EngagementState.Draft, engagement.State);

        Assert.Equal(
            EngagementState.PendingApproval,
            (await TransitionAsync(creator, engagement.Id, "submit")).State);
        Assert.Equal(
            EngagementState.Approved,
            (await TransitionAsync(creator, engagement.Id, "approve")).State);

        var roe = await CreateRoeAsync(creator, engagement.Id);
        Assert.Equal(RoeStatus.Draft, roe.Status);
        var approved = await ApproveRoeAsync(reviewer, engagement.Id, roe.Version);
        Assert.Equal(RoeStatus.Approved, approved.Status);

        var policy = await ConfigurePolicyAsync(creator, engagement.Id);
        Assert.Equal(1, policy.Version);

        Assert.Equal(
            EngagementState.Running,
            (await TransitionAsync(creator, engagement.Id, "start")).State);
        Assert.Equal(
            EngagementState.Paused,
            (await TransitionAsync(creator, engagement.Id, "pause")).State);
        Assert.Equal(
            EngagementState.Running,
            (await TransitionAsync(creator, engagement.Id, "resume")).State);
        Assert.Equal(
            EngagementState.Aborted,
            (await TransitionAsync(creator, engagement.Id, "abort")).State);

        var detail = await GetDetailAsync(creator, engagement.Id);
        Assert.Equal(EngagementState.Aborted, detail.State);
        Assert.NotNull(detail.ApprovedRoe);
        Assert.NotNull(detail.ActionPolicy);

        var audit = await GetAsync<List<AuditEntryView>>(
            creator, $"/api/governance/engagements/{engagement.Id}/audit");
        Assert.Contains(audit, entry => entry.Action == "engagement.started" || entry.Action == "engagement.Start");
        Assert.Contains(audit, entry => entry.Action == "roe.approved");
        Assert.Contains(audit, entry => entry.Action == "killswitch.stopped" || entry.Action == "engagement.Abort");
    }

    [Fact]
    public async Task Self_approval_is_rejected_for_roe_and_action_approvals()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var engagement = await CreateEngagementAsync(creator, "Self approval check");

        var roe = await CreateRoeAsync(creator, engagement.Id);
        var selfRoe = await creator.PostAsync(
            $"/api/governance/engagements/{engagement.Id}/roe/{roe.Version}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, selfRoe.StatusCode);

        var approval = await CreateApprovalAsync(creator, engagement.Id);
        var selfAction = await creator.PostAsJsonAsync(
            $"/api/governance/approvals/{approval.Id}/approve",
            new DecisionRequest("self"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, selfAction.StatusCode);

        var reviewed = await reviewer.PostAsJsonAsync(
            $"/api/governance/approvals/{approval.Id}/approve",
            new DecisionRequest("approved"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
    }

    [Fact]
    public async Task Invalid_lifecycle_transition_is_rejected()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var engagement = await CreateEngagementAsync(client, "Invalid transition");

        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{engagement.Id}/start",
            new TransitionRequest(),
            JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Stop_controls_are_enforced_and_clearable()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var engagement = await CreateRunningEngagementAsync(client, reviewer, "Stop check");

        var stop = await PostAsync<StopSummary>(
            client,
            $"/api/governance/engagements/{engagement.Id}/stop",
            new StopRequest("operator abort"));
        Assert.True(stop.IsStopped);

        var stoppedDetail = await GetDetailAsync(client, engagement.Id);
        Assert.True(stoppedDetail.Stop?.IsStopped);

        var cleared = await PostAsync<StopSummary>(
            client,
            $"/api/governance/engagements/{engagement.Id}/clear-stop",
            new { });
        Assert.False(cleared.IsStopped);

        try
        {
            var global = await PostAsync<StopSummary>(
                client,
                "/api/governance/stop/global",
                new StopRequest("platform incident"));
            Assert.True(global.IsStopped);

            var other = await CreateEngagementAsync(client, "Global stop visibility");
            var otherDetail = await GetDetailAsync(client, other.Id);
            Assert.Equal(StopScope.Global, otherDetail.Stop?.Scope);
        }
        finally
        {
            var globalClear = await client.PostAsync("/api/governance/clear-global-stop", null);
            Assert.Equal(HttpStatusCode.OK, globalClear.StatusCode);
        }
    }

    [Fact]
    public async Task Scope_evaluation_denies_out_of_scope_targets()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var engagement = await CreateRunningEngagementAsync(client, reviewer, "Scope check");

        var decision = await PostAsync<ScopeDecisionView>(
            client,
            $"/api/governance/engagements/{engagement.Id}/scope/evaluate",
            new ScopeEvaluationRequest("10.0.0.99", 443));

        Assert.False(decision.IsAllowed);
        Assert.Contains("Default deny", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_caller_identity_is_unauthorized()
    {
        using var anonymous = factory.CreateClient();

        var response = await anonymous.GetAsync("/api/governance/engagements");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Trace_search_reads_are_redacted_and_tenant_scoped()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var engagement = await CreateEngagementAsync(client, "Trace check");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var traces = scope.ServiceProvider.GetRequiredService<TraceService>();
            await traces.AppendAsync(
                tenant,
                engagement.Id,
                intentId: Guid.NewGuid(),
                workerId: "worker-1",
                toolName: "http.get",
                TraceSource.Tool,
                TraceOutcome.Allowed,
                "contact analyst@example.test password=hunter2",
                "intent:test",
                CancellationToken.None);
        }

        var page = await GetAsync<TracePage>(
            client, $"/api/governance/engagements/{engagement.Id}/traces?limit=10");
        Assert.Single(page.Items);
        Assert.DoesNotContain("analyst@example.test", page.Items[0].Excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", page.Items[0].Excerpt, StringComparison.Ordinal);

        var detail = await GetAsync<TraceDetail>(
            client, $"/api/governance/engagements/{engagement.Id}/traces/{page.Items[0].Id}");
        Assert.Contains("[REDACTED_EMAIL]", detail.Content, StringComparison.Ordinal);

        var otherTenant = await GetAsync<TracePage>(
            Client("operator-2", NewTenant()),
            $"/api/governance/engagements/{engagement.Id}/traces");
        Assert.Empty(otherTenant.Items);
    }

    [Fact]
    public async Task Graph_coverage_and_intents_are_tenant_scoped_and_partial()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var engagement = await CreateEngagementAsync(client, "Runtime view");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var graph = scope.ServiceProvider.GetRequiredService<GraphService>();
            var host = Asset.Create(
                tenant, engagement.Id, AssetType.Host, "app.lab.example", "test", "seed", DateTimeOffset.UtcNow);
            var node = ExplorationNode.Create(
                tenant, engagement.Id, ExplorationNodeType.Goal, "goal-1", "Check app",
                ExplorationCoverage.Explored, "test", DateTimeOffset.UtcNow);
            await graph.AddAssetAsync(host);
            await graph.UpsertNodeAsync(node);
            await graph.AddAnchorAsync(ExplorationAnchor.Create(
                tenant, engagement.Id, node.Id, host.Id, "evidence-1", "test"));

            var plans = scope.ServiceProvider.GetRequiredService<IPlanRepository>();
            var plan = Plan.Create(
                tenant, engagement.Id, "plan-key", "Assess", "graph-v1", "R", "mock", DateTimeOffset.UtcNow);
            await plans.SaveAsync(plan, [
                Intent.Create(
                    tenant, engagement.Id, plan.Id, IntentKind.Recon, "Read",
                    "app.lab.example", 443, "http.get", Domain.Governance.ActionClass.Passive,
                    "Read.", IntentPolicyOutcome.Allow, DateTimeOffset.UtcNow)
            ]);
        }

        var graphView = await GetAsync<GraphView>(
            client, $"/api/governance/engagements/{engagement.Id}/graph");
        var coverage = await GetAsync<CoverageReport>(
            client, $"/api/governance/engagements/{engagement.Id}/coverage");
        var intents = await GetAsync<List<IntentView>>(
            client, $"/api/governance/engagements/{engagement.Id}/intents");

        Assert.Single(graphView.Assets);
        Assert.Single(graphView.Nodes);
        Assert.False(coverage.IsComplete);
        Assert.Equal(ExplorationCoverage.Explored, coverage.Assets.Single().Status);
        Assert.Single(intents);
        Assert.Equal(IntentStatus.Pending, intents[0].Status);

        var otherTenant = Client("operator-2", NewTenant());
        var otherGraph = await GetAsync<GraphView>(
            otherTenant, $"/api/governance/engagements/{engagement.Id}/graph");
        var otherIntents = await GetAsync<List<IntentView>>(
            otherTenant, $"/api/governance/engagements/{engagement.Id}/intents");
        Assert.Empty(otherGraph.Assets);
        Assert.Empty(otherIntents);
    }

    [Fact]
    public async Task Templates_endpoint_returns_tenant_templates()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);

        var templates = await GetAsync<List<TemplateListItem>>(
            client, "/api/governance/templates");

        Assert.Empty(templates);
    }

    private static async Task<EngagementListItem> CreateRunningEngagementAsync(
        HttpClient creator,
        HttpClient reviewer,
        string name)
    {
        var engagement = await CreateEngagementAsync(creator, name);
        await TransitionAsync(creator, engagement.Id, "submit");
        await TransitionAsync(reviewer, engagement.Id, "approve");
        var roe = await CreateRoeAsync(creator, engagement.Id);
        await ApproveRoeAsync(reviewer, engagement.Id, roe.Version);
        await ConfigurePolicyAsync(creator, engagement.Id);
        return await TransitionAsync(creator, engagement.Id, "start");
    }

    private static async Task<EngagementListItem> CreateEngagementAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements",
            new CreateEngagementRequest(name),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<EngagementListItem>(JsonOptions))!;
    }

    private static async Task<EngagementDetailView> GetDetailAsync(HttpClient client, Guid id)
    {
        var detail = await GetAsync<EngagementDetailView>(
            client, $"/api/governance/engagements/{id}");
        return detail;
    }

    private static async Task<EngagementListItem> TransitionAsync(
        HttpClient client,
        Guid id,
        string action)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/{action}",
            new TransitionRequest(),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<EngagementListItem>(JsonOptions))!;
    }

    private static async Task<RoeSummary> CreateRoeAsync(HttpClient client, Guid engagementId)
    {
        var now = DateTimeOffset.UtcNow;
        var request = new CreateRoeRequest(
            "Example Customer Security",
            new string('a', 64),
            "signature-id=test",
            now.AddHours(-1),
            now.AddHours(2),
            "UTC",
            ["app.lab.example"],
            ["admin.lab.example"],
            [ActionClass.Passive, ActionClass.ActiveRead, ActionClass.Destructive],
            [new RateLimitRequest("actions", 30, 60)]);

        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/roe",
            request,
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<RoeSummary>(JsonOptions))!;
    }

    private static async Task<RoeSummary> ApproveRoeAsync(
        HttpClient client,
        Guid engagementId,
        int version)
    {
        var response = await client.PostAsync(
            $"/api/governance/engagements/{engagementId}/roe/{version}/approve", null);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<RoeSummary>(JsonOptions))!;
    }

    private static async Task<ActionPolicySummary> ConfigurePolicyAsync(
        HttpClient client,
        Guid engagementId)
    {
        var modes = new Dictionary<ActionClass, ApprovalMode>
        {
            [ActionClass.Passive] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
            [ActionClass.Destructive] = ApprovalMode.RequireApproval
        };
        var response = await client.PutAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/policy",
            new ConfigureActionPolicyRequest(modes),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<ActionPolicySummary>(JsonOptions))!;
    }

    private static async Task<ApprovalSummary> CreateApprovalAsync(HttpClient client, Guid engagementId)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/approvals",
            new CreateApprovalRequest(
                "http.get",
                ActionClass.ActiveRead,
                "app.lab.example",
                443,
                "Verify the page.",
                DateTimeOffset.UtcNow.AddMinutes(10)),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<ApprovalSummary>(JsonOptions))!;
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new Xunit.Sdk.XunitException(
                $"Expected success but got {(int)response.StatusCode}: {body}");
        }
    }
}