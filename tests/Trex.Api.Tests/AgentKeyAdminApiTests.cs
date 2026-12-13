using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Domain.Audit;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class AgentKeyAdminApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] ReadEvidenceCapability = ["ReadEvidence"];

    [Fact]
    public async Task Admin_can_create_list_rotate_and_revoke_a_key()
    {
        var admin = await SignInAsync("admin-token");

        var created = await PostAsync<ApiKeyCreated>(
            admin, "/api/identity/agent-keys",
            new { name = "scanner", capabilities = ReadEvidenceCapability });
        Assert.False(string.IsNullOrWhiteSpace(created.PlaintextKey));
        Assert.Contains("ReadEvidence", created.Capabilities);

        var list = await GetAsync<List<ApiKeySummary>>(admin, "/api/identity/agent-keys");
        var summary = Assert.Single(list, item => item.Id == created.Id);
        Assert.Null(summary.RevokedAtUtc);
        Assert.DoesNotContain("PlaintextKey", JsonSerializer.Serialize(summary));
        Assert.DoesNotContain(created.PlaintextKey, JsonSerializer.Serialize(summary));

        var rotated = await PostAsync<ApiKeyCreated>(
            admin, $"/api/identity/agent-keys/{created.Id}/rotate", new { });
        Assert.False(string.IsNullOrWhiteSpace(rotated.PlaintextKey));
        Assert.NotEqual(created.PlaintextKey, rotated.PlaintextKey);

        var revoke = await admin.PostAsync(
            $"/api/identity/agent-keys/{created.Id}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
    }

    [Fact]
    public async Task Operator_cannot_use_agent_key_endpoints()
    {
        var operatorClient = await SignInAsync("operator-token");

        Assert.Equal(HttpStatusCode.Forbidden,
            (await operatorClient.GetAsync("/api/identity/agent-keys")).StatusCode);
        var create = await operatorClient.PostAsJsonAsync(
            "/api/identity/agent-keys",
            new { name = "x", capabilities = ReadEvidenceCapability },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Cross_tenant_key_returns_not_found()
    {
        var admin = await SignInAsync("admin-token");
        var otherId = await CreateKeyAsync("tenant-b", "other-scanner");

        var rotate = await admin.PostAsJsonAsync(
            $"/api/identity/agent-keys/{otherId}/rotate", new { }, JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, rotate.StatusCode);
    }

    [Fact]
    public async Task Revoked_key_cannot_authenticate_to_mcp()
    {
        var admin = await SignInAsync("admin-token");
        var created = await PostAsync<ApiKeyCreated>(
            admin, "/api/identity/agent-keys",
            new { name = "scanner", capabilities = ReadEvidenceCapability });

        var revoke = await admin.PostAsync(
            $"/api/identity/agent-keys/{created.Id}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", created.PlaintextKey);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
                Encoding.UTF8,
                "application/json")
        };
        var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(-32001, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    private async Task<Guid> CreateKeyAsync(string tenant, string name)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        var created = await scope.ServiceProvider.GetRequiredService<ApiKeyService>().CreateAsync(
            tenant,
            name,
            new HashSet<Capability> { Capability.ReadEvidence },
            null,
            new ActorContext("admin-2", AuditActorCategory.Human),
            Guid.NewGuid().ToString("N"));
        return created.Id;
    }

    private async Task<HttpClient> SignInAsync(string token)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        (await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = token }))
            .EnsureSuccessStatusCode();
        return client;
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
}