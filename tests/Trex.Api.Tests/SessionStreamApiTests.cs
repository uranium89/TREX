using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class SessionStreamApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Session_streams_are_derived_from_audit_and_tenant_scoped()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var other = Client("operator-2", NewTenant());

        var engagement = await CreateEngagementAsync(client, "Session target");
        var sessions = await GetAsync<SessionStreamView>(
            client, $"/api/governance/engagements/{engagement.Id}/sessions");

        Assert.Equal(engagement.Id, sessions.EngagementId);
        Assert.NotEqual(default, sessions.GeneratedAtUtc);
        Assert.Contains(sessions.SystemEvents, item => item.Title == "engagement.created");
        Assert.Contains(sessions.MainAgent, item => item.Title == "engagement.created");
        Assert.Contains(sessions.SystemEvents, item => item.Kind == "audit");

        var crossTenant = await other.GetAsync(
            $"/api/governance/engagements/{engagement.Id}/sessions");
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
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