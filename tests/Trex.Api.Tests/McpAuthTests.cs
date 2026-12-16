using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Trex.Api.Mcp;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Domain.Audit;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class McpAuthTests(ApiFactory factory)
{
    [Fact]
    public async Task Valid_key_authenticates_and_initialize_succeeds()
    {
        var key = await CreateKeyAsync();
        using var client = factory.CreateClient();

        var response = await PostRpcAsync(client, InitializeJson, key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "2024-11-05",
            document.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public async Task Missing_and_malformed_headers_return_32001()
    {
        using var client = factory.CreateClient();

        var missing = await PostRpcAsync(client, InitializeJson, null);
        Assert.Equal(-32001, ErrorCode(await missing.Content.ReadAsStringAsync()));

        using var bad = factory.CreateClient();
        bad.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", "abc");
        var malformed = await PostRpcAsync(bad, InitializeJson, null);
        Assert.Equal(-32001, ErrorCode(await malformed.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Unknown_key_returns_32001()
    {
        using var client = factory.CreateClient();
        var response = await PostRpcAsync(client, InitializeJson, "not-a-real-key");

        Assert.Equal(-32001, ErrorCode(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Revoked_key_returns_32001()
    {
        var created = await CreateKeyWithIdAsync();
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApiKeyService>().RevokeAsync(
                created.TenantId,
                created.Id,
                new ActorContext("admin", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));
        }

        using var client = factory.CreateClient();
        var response = await PostRpcAsync(client, InitializeJson, created.PlaintextKey);

        Assert.Equal(-32001, ErrorCode(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Overlong_key_header_is_rejected()
    {
        using var client = factory.CreateClient();
        var response = await PostRpcAsync(client, InitializeJson, new string('k', 300));

        Assert.Equal(-32001, ErrorCode(await response.Content.ReadAsStringAsync()));
    }

    private const string InitializeJson =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""";

    private async Task<string> CreateKeyAsync() =>
        (await CreateKeyWithIdAsync()).PlaintextKey;

    private async Task<(string PlaintextKey, string TenantId, Guid Id)> CreateKeyWithIdAsync()
    {
        var tenant = $"tenant-{Guid.NewGuid():N}";
        using var scope = factory.Services.CreateScope();
        var created = await scope.ServiceProvider
            .GetRequiredService<ApiKeyService>()
            .CreateAsync(
                tenant,
                "mcp-auth-test",
                new HashSet<Capability> { Capability.ReadEvidence },
                null,
                new ActorContext("admin", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));
        return (created.PlaintextKey, tenant, created.Id);
    }

    private static async Task<HttpResponseMessage> PostRpcAsync(
        HttpClient client,
        string json,
        string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return await client.SendAsync(request);
    }

    private static int ErrorCode(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("error").GetProperty("code").GetInt32();
    }
}

/// <summary>Unit test for the in-memory MCP request limiter (no HTTP, no database).</summary>
public sealed class McpRequestLimiterTests
{
    [Fact]
    public void Exceeding_the_window_returns_false_with_retry_after()
    {
        var limiter = new McpRequestLimiter(TimeProvider.System);

        for (var attempt = 0; attempt < McpRequestLimiter.PerClientLimit; attempt++)
        {
            Assert.True(limiter.TryAcquireForClient("127.0.0.1", out _));
        }

        Assert.False(limiter.TryAcquireForClient("127.0.0.1", out var retryAfter));
        Assert.True(retryAfter > TimeSpan.Zero);
    }

    [Fact]
    public void Different_keys_do_not_share_a_window()
    {
        var limiter = new McpRequestLimiter(TimeProvider.System);

        Assert.True(limiter.TryAcquireForClient("127.0.0.1", out _));
        Assert.True(limiter.TryAcquireForClient("127.0.0.2", out _));
        Assert.True(limiter.TryAcquireForKey("hash-a", out _));
        Assert.True(limiter.TryAcquireForKey("hash-b", out _));
    }
}