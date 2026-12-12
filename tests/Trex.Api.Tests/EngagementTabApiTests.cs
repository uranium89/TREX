using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Credentials;
using Trex.Application.Findings;
using Trex.Application.Governance.Contracts;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class EngagementTabApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Credentials_are_masked_and_reveal_requires_raw_capability()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("operator-1", tenant);
        var otherClient = Client("operator-2", other);
        var engagement = await CreateEngagementAsync(client, "Credential target");

        var stored = await PostAsync<CredentialListItem>(
            client,
            $"/api/governance/engagements/{engagement.Id}/credentials",
            new StoreCredentialRequest(
                engagement.Id,
                "svc-portal",
                "portal.lab.example",
                "Password",
                "discovery:test",
                "super-secret-password"));
        Assert.Equal("••••••••", stored.MaskedPreview);
        Assert.DoesNotContain("super-secret-password", JsonSerializer.Serialize(stored));

        var list = await GetAsync<List<CredentialListItem>>(
            client, $"/api/governance/engagements/{engagement.Id}/credentials");
        Assert.Single(list);
        Assert.Equal("••••••••", list[0].MaskedPreview);
        Assert.DoesNotContain("super-secret-password", JsonSerializer.Serialize(list));

        var otherList = await GetAsync<List<CredentialListItem>>(
            otherClient, $"/api/governance/engagements/{engagement.Id}/credentials");
        Assert.Empty(otherList);

        var reveal = await client.PostAsJsonAsync(
            $"/api/governance/credentials/{stored.Id}/reveal", new { }, JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, reveal.StatusCode);
    }

    [Fact]
    public async Task Retest_history_and_approval_history_are_scoped_to_the_engagement()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var engagement = await CreateEngagementAsync(client, "History target");

        Assert.Empty(await GetAsync<List<EngagementRetestItem>>(
            client, $"/api/governance/engagements/{engagement.Id}/retests"));

        var approval = await PostAsync<ApprovalSummary>(
            client,
            $"/api/governance/engagements/{engagement.Id}/approvals",
            new CreateApprovalRequest(
                "http.get",
                ActionClass.ActiveRead,
                "app.lab.example",
                443,
                "History check.",
                DateTimeOffset.UtcNow.AddMinutes(10)));
        var denied = await reviewer.PostAsJsonAsync(
            $"/api/governance/approvals/{approval.Id}/deny",
            new DecisionRequest("not needed"),
            JsonOptions);
        denied.EnsureSuccessStatusCode();

        var history = await GetAsync<List<ApprovalSummary>>(
            client, $"/api/governance/engagements/{engagement.Id}/approvals/history");
        Assert.Contains(history, item =>
            item.Id == approval.Id
            && item.Status == ApprovalStatus.Denied
            && item.DecidedBy == "reviewer-1");
    }

    [Fact]
    public async Task Test_assets_endpoint_returns_an_empty_scoped_list_for_a_new_engagement()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var engagement = await CreateEngagementAsync(client, "Assets target");

        var assets = await GetAsync<List<TestAssetView>>(
            client, $"/api/governance/engagements/{engagement.Id}/test-assets");
        Assert.Empty(assets);
    }

    private static async Task<EngagementWorkspaceRow> CreateEngagementAsync(
        HttpClient client,
        string name) =>
        await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest(name));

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