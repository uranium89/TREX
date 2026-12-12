using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class OperatorShellApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Search_is_tenant_scoped_and_never_returns_another_tenants_engagement()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var clientA = Client("operator-a", tenantA);
        var clientB = Client("operator-b", tenantB);

        var engagement = await CreateEngagementAsync(clientA, "Northwind perimeter review");

        var own = await SearchAsync(clientA, "Northwind");
        Assert.Contains(own.Items, item =>
            item.Kind == "engagement"
            && item.Id == engagement.Id.ToString("D")
            && item.Route == $"/engagements/{engagement.Id:D}");

        var other = await SearchAsync(clientB, "Northwind");
        Assert.DoesNotContain(other.Items, item => item.Kind == "engagement");
    }

    [Fact]
    public async Task Search_returns_navigation_targets_and_caps_results_at_twenty()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);

        for (var index = 1; index <= 21; index++)
        {
            await CreateEngagementAsync(client, $"Bulk target {index:D2}");
        }

        var response = await SearchAsync(client, "Bulk");
        Assert.Equal(20, response.Items.Count);

        var navigation = await SearchAsync(client, "findings");
        Assert.Contains(navigation.Items, item =>
            item.Kind == "page" && item.Route == "/findings");
    }

    [Fact]
    public async Task Pending_approval_count_is_tenant_scoped_and_updates_after_decision()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var requester = Client("requester", tenantA);
        var reviewer = Client("reviewer", tenantA);
        var other = Client("other", tenantB);

        var engagement = await CreateEngagementAsync(requester, "Approval counter");
        Assert.Equal(0, (await PendingCountAsync(requester)).PendingCount);

        var approval = await CreateApprovalAsync(requester, engagement.Id);
        Assert.Equal(1, (await PendingCountAsync(requester)).PendingCount);

        Assert.Equal(0, (await PendingCountAsync(other)).PendingCount);

        var decided = await reviewer.PostAsJsonAsync(
            $"/api/governance/approvals/{approval.Id}/approve",
            new DecisionRequest("approved"),
            JsonOptions);
        decided.EnsureSuccessStatusCode();
        Assert.Equal(0, (await PendingCountAsync(requester)).PendingCount);
    }

    private static async Task<GlobalSearchResponse> SearchAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync(
            $"/api/governance/search?q={Uri.EscapeDataString(query)}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<GlobalSearchResponse>(JsonOptions))!;
    }

    private static async Task<PendingApprovalCount> PendingCountAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/governance/approvals/pending-count");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PendingApprovalCount>(JsonOptions))!;
    }

    private static async Task<EngagementListItem> CreateEngagementAsync(
        HttpClient client,
        string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements",
            new CreateEngagementRequest(name),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<EngagementListItem>(JsonOptions))!;
    }

    private static async Task<ApprovalSummary> CreateApprovalAsync(
        HttpClient client,
        Guid engagementId)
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

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        throw new InvalidOperationException(
            $"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
