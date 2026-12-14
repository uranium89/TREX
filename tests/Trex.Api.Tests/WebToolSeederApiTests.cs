using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Governance.Contracts;
using Trex.Application.Tools;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class WebToolSeederApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Seeding_web_defaults_is_idempotent_and_registers_three_tools()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);

        var first = await PostAsync<SeedView>(client, "/api/system/tools/seed-web-defaults");
        var second = await PostAsync<SeedView>(client, "/api/system/tools/seed-web-defaults");

        Assert.True(first.ServerCreated);
        Assert.False(second.ServerCreated);
        Assert.Equal(3, first.Tools.Count);
        Assert.Equal(
            first.Tools.Select(tool => tool.Id).Order(),
            second.Tools.Select(tool => tool.Id).Order());
        Assert.Contains(first.Tools, tool => tool.Name == "web.http_inspect" && tool.ActionClass == "Passive");
        Assert.Contains(first.Tools, tool => tool.Name == "web.passive_checks" && tool.ActionClass == "Passive");
        Assert.Contains(first.Tools, tool => tool.Name == "web.crawl_links" && tool.ActionClass == "ActiveRead");
    }

    [Fact]
    public async Task Url_engagement_allowlists_the_seeded_web_tools()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        await PostAsync<SeedView>(client, "/api/system/tools/seed-web-defaults");

        var now = DateTimeOffset.UtcNow;
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            new CreateUrlEngagementRequest(
                "http://thaotinvu.com/",
                null,
                "Example Customer Security",
                new string('b', 64),
                "signature-id=test",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC"),
            JsonOptions);
        await EnsureSuccessAsync(response);
        var setup = (await response.Content
            .ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;

        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IToolRegistryRepository>();
        var allowlist = await repository.ListAllowlistAsync(
            tenant, setup.Engagement.Id, CancellationToken.None);

        Assert.Equal(3, allowlist.Count);
        Assert.All(allowlist, entry => Assert.True(entry.IsEnabled));
        var tools = await repository.ListToolsAsync(tenant, CancellationToken.None);
        Assert.All(
            allowlist,
            entry => Assert.Contains(
                tools,
                tool => tool.Id == entry.ToolId && tool.Version == entry.ToolVersion));
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private static async Task<T> PostAsync<T>(HttpClient client, string path)
    {
        var response = await client.PostAsync(path, null);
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

    private sealed record SeededTool(Guid Id, string Name, int Version, string ActionClass, bool Enabled);

    private sealed record SeedView(bool ServerCreated, IReadOnlyList<SeededTool> Tools);
}