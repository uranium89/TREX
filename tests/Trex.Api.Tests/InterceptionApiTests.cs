using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class InterceptionApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Interception_rules_are_tenant_scoped_and_argv_validated()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("operator-1", tenant);
        var otherClient = Client("operator-2", other);

        var rule = await PostAsync<InterceptionRuleView>(
            client,
            "/api/governance/interception-rules",
            new CreateInterceptionRuleRequest(
                null,
                "Allow git status",
                "ArgvPrefix",
                "[\"git\", \"status\"]",
                "Allow",
                "Safe read-only command",
                200));

        Assert.Equal("ArgvPrefix", rule.MatcherKind);
        Assert.Single(await GetAsync<List<InterceptionRuleView>>(
            client, "/api/governance/interception-rules"));
        Assert.Empty(await GetAsync<List<InterceptionRuleView>>(
            otherClient, "/api/governance/interception-rules"));

        var invalid = await client.PostAsJsonAsync(
            "/api/governance/interception-rules",
            new CreateInterceptionRuleRequest(
                null, "Wrapper", "ArgvPrefix", "[\"bash\", \"-c\"]", "Allow", "bad", 1),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var matched = await PostAsync<InterceptionRuleTestResult>(
            client,
            "/api/governance/interception-rules/test",
            new InterceptionRuleTestRequest("ArgvPrefix", "[\"git\", \"status\"]", "git status --short"));
        Assert.True(matched.Matched);

        var injected = await PostAsync<InterceptionRuleTestResult>(
            client,
            "/api/governance/interception-rules/test",
            new InterceptionRuleTestRequest("ArgvPrefix", "[\"git\", \"status\"]", "git status; rm -rf /"));
        Assert.False(injected.Matched);

        var deleted = await client.DeleteAsync(
            $"/api/governance/interception-rules/{rule.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Approval_records_are_filterable_and_tenant_scoped()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var requester = Client("requester", tenant);
        var reviewer = Client("reviewer", tenant);
        var otherClient = Client("other", other);

        var engagement = await PostAsync<EngagementWorkspaceRow>(
            requester,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest("Approval record target"));
        var approval = await PostAsync<ApprovalSummary>(
            requester,
            $"/api/governance/engagements/{engagement.Id}/approvals",
            new CreateApprovalRequest(
                "http.delete",
                ActionClass.Destructive,
                "app.lab.example",
                443,
                "Destructive check.",
                DateTimeOffset.UtcNow.AddMinutes(10)));

        var pending = await GetAsync<ApprovalRecordPage>(
            requester, "/api/governance/approvals?status=Pending&page=1&pageSize=20");
        Assert.Contains(pending.Items, item => item.Id == approval.Id);

        var denied = await reviewer.PostAsJsonAsync(
            $"/api/governance/approvals/{approval.Id}/deny",
            new DecisionRequest("not needed"),
            JsonOptions);
        denied.EnsureSuccessStatusCode();

        var decided = await GetAsync<ApprovalRecordPage>(
            requester, "/api/governance/approvals?status=Denied&decidedBy=reviewer&page=1&pageSize=20");
        Assert.Contains(decided.Items, item =>
            item.Id == approval.Id && item.DecidedBy == "reviewer");

        var otherPage = await GetAsync<ApprovalRecordPage>(
            otherClient, "/api/governance/approvals?page=1&pageSize=20");
        Assert.DoesNotContain(otherPage.Items, item => item.Id == approval.Id);
    }

    [Fact]
    public async Task Asset_interception_rules_round_trip()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);

        var rule = await PostAsync<AssetInterceptionRuleView>(
            client,
            "/api/governance/asset-interception",
            new CreateAssetInterceptionRuleRequest(
                "*.lab.example", "DomainSuffix", "RequireApproval", "Lab targets"));
        Assert.Equal("RequireApproval", rule.GateMode);

        var rules = await GetAsync<List<AssetInterceptionRuleView>>(
            client, "/api/governance/asset-interception");
        Assert.Single(rules);

        var deleted = await client.DeleteAsync(
            $"/api/governance/asset-interception/{rule.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";
}