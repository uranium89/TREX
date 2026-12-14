using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Application.Llm;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class LlmAdminApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Profiles_mask_keys_are_tenant_scoped_and_only_one_is_active()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("admin", tenant);
        var otherClient = Client("admin", other);
        var key = "sk-supersecretvalue1234";

        var first = await PostAsync<LlmProfileView>(
            client,
            "/api/system/llm/profiles",
            Profile("primary", key));
        Assert.Equal("1234", first.KeySuffix);
        Assert.DoesNotContain(key, JsonSerializer.Serialize(first));

        var second = await PostAsync<LlmProfileView>(
            client,
            "/api/system/llm/profiles",
            Profile("secondary", "sk-othervalue5678"));
        var activated = await PostAsync<LlmProfileView>(
            client,
            $"/api/system/llm/profiles/{second.Id}/activate",
            new { });
        Assert.True(activated.IsActiveDefault);

        var profiles = await GetAsync<List<LlmProfileView>>(client, "/api/system/llm/profiles");
        Assert.Single(profiles, item => item.IsActiveDefault);
        Assert.Equal(second.Id, profiles.Single(item => item.IsActiveDefault).Id);
        Assert.DoesNotContain(profiles, item => item.KeySuffix == key);

        Assert.Empty(await GetAsync<List<LlmProfileView>>(otherClient, "/api/system/llm/profiles"));
    }

    [Fact]
    public async Task Retry_policy_and_engagement_chain_round_trip()
    {
        var tenant = NewTenant();
        var client = Client("admin", tenant);
        var profile = await PostAsync<LlmProfileView>(
            client,
            "/api/system/llm/profiles",
            Profile("primary", "sk-value00001111"));
        var engagement = await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest("LLM target"));

        var policy = await PutAsync<LlmRetryPolicyView>(
            client,
            "/api/system/llm/retry-policy",
            new LlmRetryPolicyView(4, 500, 9000, 120, false));
        Assert.Equal(4, policy.MaxRetries);
        Assert.False(policy.PoolFailoverEnabled);

        var invalid = await client.PutAsJsonAsync(
            "/api/system/llm/retry-policy",
            new LlmRetryPolicyView(1, 5000, 100, 60, true),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var chain = await PutAsync<EngagementLlmView>(
            client,
            $"/api/governance/engagements/{engagement.Id}/llm",
            new EngagementLlmView(engagement.Id, [profile.Id], true));
        Assert.True(chain.RotateWorkers);
        Assert.Single(chain.ProfileIds);

        var fetched = await GetAsync<EngagementLlmView>(
            client, $"/api/governance/engagements/{engagement.Id}/llm");
        Assert.Equal(profile.Id, fetched.ProfileIds[0]);

        Guid[] chainIds = [profile.Id, Guid.NewGuid()];
        var rotated = LlmWorkerRotation.Order(chainIds, "intent-1", true);
        Assert.Equal(chainIds.Length, rotated.Count);
        Assert.Equal(chainIds.OrderBy(id => id), rotated.OrderBy(id => id));
        Assert.Equal(chainIds, LlmWorkerRotation.Order(chainIds, "intent-1", false));
    }

    [Fact]
    public async Task Pi_profile_requires_no_api_key_and_status_fails_closed_when_disabled()
    {
        var tenant = NewTenant();
        var client = Client("admin", tenant);

        var profile = await PostAsync<LlmProfileView>(
            client,
            "/api/system/llm/profiles",
            new CreateLlmProfileRequest("pi-harness", "Pi", "", null, null, 60, 1, 5, "auto"));
        Assert.Equal("pi-oauth", profile.KeySuffix);
        Assert.Equal("auto", profile.ModelId);

        var activated = await PostAsync<LlmProfileView>(
            client,
            $"/api/system/llm/profiles/{profile.Id}/activate",
            new { });
        Assert.True(activated.IsActiveDefault);

        var status = await GetAsync<PiBridgeStatusView>(client, "/api/system/llm/pi/status");
        Assert.False(status.Configured);
        Assert.False(status.Reachable);
        Assert.Empty(status.AvailableModels);
        Assert.Empty(status.AuthenticatedProviders);
    }

    [Fact]
    public async Task Pi_profile_rejects_an_unsupported_thinking_mode()
    {
        var client = Client("admin", NewTenant());

        var response = await client.PostAsJsonAsync(
            "/api/system/llm/profiles",
            new CreateLlmProfileRequest("pi-harness", "Pi", "auto", null, null, 60, 1, 5, "extreme"),
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static CreateLlmProfileRequest Profile(string name, string key) =>
        new(name, "OpenAi", "gpt-test", null, key, 60, 1, 10, "off");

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

    private static async Task<T> PutAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PutAsJsonAsync(path, body, JsonOptions);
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