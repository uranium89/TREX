using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class EngagementWorkspaceApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Workspace_creation_is_draft_and_carries_metadata()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var category = await CreateCategoryAsync(client, "Web apps", "#0B5CAD");

        var row = await CreateWorkspaceEngagementAsync(
            client,
            new CreateWorkspaceEngagementRequest(
                "Customer portal", "External portal", "Find auth bypass", category.Id));

        Assert.Equal(EngagementState.Draft, row.State);
        Assert.Equal("External portal", row.Description);
        Assert.Equal("Find auth bypass", row.Goal);
        Assert.Equal(category.Id, row.CategoryId);
        Assert.Equal("Web apps", row.CategoryName);
        Assert.False(row.IsStarred);
    }

    [Fact]
    public async Task Workspace_list_filters_searches_and_isolates_tenants()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var clientA = Client("operator-a", tenantA);
        var clientB = Client("operator-b", tenantB);
        var category = await CreateCategoryAsync(clientA, "Internal", "#17653B");

        await CreateWorkspaceEngagementAsync(
            clientA, new CreateWorkspaceEngagementRequest("Alpha portal", Goal: "auth bypass", CategoryId: category.Id));
        await CreateWorkspaceEngagementAsync(
            clientA, new CreateWorkspaceEngagementRequest("Beta mobile", Goal: "jailbreak check"));
        await CreateWorkspaceEngagementAsync(
            clientA, new CreateWorkspaceEngagementRequest("Gamma cloud"));
        var beta = await ListAsync(clientA, "q=Beta");
        Assert.Single(beta.Items);
        Assert.Equal("Beta mobile", beta.Items[0].Name);

        var byGoal = await ListAsync(clientA, "q=auth%20bypass");
        Assert.Single(byGoal.Items);
        Assert.Equal("Alpha portal", byGoal.Items[0].Name);

        var byCategory = await ListAsync(clientA, $"categoryId={category.Id:D}");
        Assert.Single(byCategory.Items);

        var paged = await ListAsync(clientA, "page=1&pageSize=20");
        Assert.Equal(3, paged.Total);
        Assert.Equal(3, paged.Items.Count);

        await CreateWorkspaceEngagementAsync(
            clientB, new CreateWorkspaceEngagementRequest("Beta mobile"));
        var otherTenant = await ListAsync(clientB, "q=Beta");
        Assert.Single(otherTenant.Items);
        Assert.DoesNotContain(
            (await ListAsync(clientB, string.Empty)).Items,
            item => item.Name == "Alpha portal");
    }

    [Fact]
    public async Task Star_and_concurrency_settings_round_trip_and_validate()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var row = await CreateWorkspaceEngagementAsync(
            client, new CreateWorkspaceEngagementRequest("Star me"));

        var starred = await PostAsync<EngagementWorkspaceRow>(
            client, $"/api/governance/engagements/{row.Id}/star", new { });
        Assert.True(starred.IsStarred);
        var unstarred = await PostAsync<EngagementWorkspaceRow>(
            client, $"/api/governance/engagements/{row.Id}/star", new { });
        Assert.False(unstarred.IsStarred);

        var defaults = await GetAsync<ConcurrencySettingsView>(
            client, "/api/governance/settings/concurrency");
        Assert.InRange(defaults.MaxConcurrentWorkers, 1, 100);

        var updated = await PutAsync<ConcurrencySettingsView>(
            client,
            "/api/governance/settings/concurrency",
            new ConcurrencySettingsView(7));
        Assert.Equal(7, updated.MaxConcurrentWorkers);
        Assert.Equal(
            7,
            (await GetAsync<ConcurrencySettingsView>(
                client, "/api/governance/settings/concurrency")).MaxConcurrentWorkers);

        var invalid = await client.PutAsJsonAsync(
            "/api/governance/settings/concurrency",
            new ConcurrencySettingsView(0),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Categories_are_tenant_scoped_and_deletion_unassigns_tasks()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var clientA = Client("operator-a", tenantA);
        var clientB = Client("operator-b", tenantB);

        var category = await CreateCategoryAsync(clientA, "Red team", "#9C1C1C");
        var row = await CreateWorkspaceEngagementAsync(
            clientA,
            new CreateWorkspaceEngagementRequest("Category task", CategoryId: category.Id));

        Assert.Empty(await GetAsync<List<EngagementCategoryView>>(
            clientB, "/api/governance/categories"));

        var renamed = await PutAsync<EngagementCategoryView>(
            clientA,
            $"/api/governance/categories/{category.Id}",
            new CreateCategoryRequest("Purple team", "#A84800"));
        Assert.Equal("Purple team", renamed.Name);

        var deleted = await clientA.DeleteAsync(
            $"/api/governance/categories/{category.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var page = await ListAsync(clientA, "q=Category%20task");
        Assert.Null(page.Items[0].CategoryId);
        Assert.Null(page.Items[0].CategoryName);
    }

    [Fact]
    public async Task Completed_engagement_archives_and_restores_as_draft()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var running = await CreateRunningEngagementAsync(creator, reviewer, "Archive me");

        var completed = await TransitionAsync(creator, running.Id, "complete");
        Assert.Equal(EngagementState.Completed, completed.State);

        var archived = await PostAsync<EngagementArchiveSummary>(
            creator, $"/api/governance/engagements/{running.Id}/archive", new { });
        Assert.Equal("Verified", archived.Status);

        var archives = await GetAsync<List<EngagementArchiveSummary>>(
            creator, "/api/governance/archives");
        Assert.Contains(archives, item => item.Id == archived.Id && item.Status == "Verified");

        var restore = await PostAsync<ArchiveRestoreResponse>(
            creator, $"/api/governance/archives/{archived.Id}/restore", new { });
        Assert.False(restore.AlreadyRestored);

        var restored = await GetAsync<EngagementDetailView>(
            creator, $"/api/governance/engagements/{restore.EngagementId}");
        Assert.Equal(EngagementState.Draft, restored.State);
        Assert.NotEqual(running.Id, restored.Id);

        var source = await GetAsync<EngagementDetailView>(
            creator, $"/api/governance/engagements/{running.Id}");
        Assert.Equal(EngagementState.Completed, source.State);
    }

    private static async Task<EngagementWorkspacePage> ListAsync(HttpClient client, string query)
    {
        var suffix = string.IsNullOrWhiteSpace(query) ? string.Empty : $"&{query}";
        return await GetAsync<EngagementWorkspacePage>(
            client, $"/api/governance/engagements?archived=false{suffix}");
    }

    private static async Task<EngagementCategoryView> CreateCategoryAsync(
        HttpClient client,
        string name,
        string color) =>
        await PostAsync<EngagementCategoryView>(
            client,
            "/api/governance/categories",
            new CreateCategoryRequest(name, color));

    private static async Task<EngagementWorkspaceRow> CreateWorkspaceEngagementAsync(
        HttpClient client,
        CreateWorkspaceEngagementRequest request) =>
        await PostAsync<EngagementWorkspaceRow>(
            client, "/api/governance/engagements/workspace", request);

    private static async Task<EngagementWorkspaceRow> CreateRunningEngagementAsync(
        HttpClient creator,
        HttpClient reviewer,
        string name)
    {
        var row = await CreateWorkspaceEngagementAsync(
            creator, new CreateWorkspaceEngagementRequest(name));
        await TransitionAsync(creator, row.Id, "submit");
        await TransitionAsync(creator, row.Id, "approve");
        var now = DateTimeOffset.UtcNow;
        var roe = await PostAsync<RoeSummary>(
            creator,
            $"/api/governance/engagements/{row.Id}/roe",
            new CreateRoeRequest(
                "Example Customer",
                new string('a', 64),
                "signature-id=test",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC",
                ["app.lab.example"],
                ["admin.lab.example"],
                [ActionClass.Passive, ActionClass.ActiveRead],
                [new RateLimitRequest("actions", 30, 60)]));
        var approved = await creator.PostAsync(
            $"/api/governance/engagements/{row.Id}/roe/{roe.Version}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, approved.StatusCode);
        var reviewerApprove = await reviewer.PostAsync(
            $"/api/governance/engagements/{row.Id}/roe/{roe.Version}/approve", null);
        reviewerApprove.EnsureSuccessStatusCode();

        var modes = new Dictionary<ActionClass, ApprovalMode>
        {
            [ActionClass.Passive] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
            [ActionClass.Destructive] = ApprovalMode.RequireApproval
        };
        var policy = await creator.PutAsJsonAsync(
            $"/api/governance/engagements/{row.Id}/policy",
            new ConfigureActionPolicyRequest(modes),
            JsonOptions);
        policy.EnsureSuccessStatusCode();

        await TransitionAsync(creator, row.Id, "start");
        return row;
    }

    private static async Task<EngagementListItem> TransitionAsync(
        HttpClient client,
        Guid id,
        string action) =>
        await PostAsync<EngagementListItem>(
            client,
            $"/api/governance/engagements/{id}/{action}",
            new TransitionRequest());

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

    private static async Task<T> PutAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PutAsJsonAsync(path, body, JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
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