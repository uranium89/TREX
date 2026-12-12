using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Domain.Graph;
using Trex.Infrastructure.Graph;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class GlobalAssetsApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Assets_are_tenant_scoped_and_support_the_structured_dsl()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var engagementA = Guid.NewGuid();
        var engagementB = Guid.NewGuid();
        var hostId = Guid.NewGuid();
        var endpointId = Guid.NewGuid();
        await SeedAsync(tenantA, engagementA, hostId, endpointId, "app.lab.example");
        await SeedAsync(tenantB, engagementB, Guid.NewGuid(), Guid.NewGuid(), "other.example");

        var client = Client("operator-a", tenantA);
        var all = await SearchAsync(client, string.Empty);
        Assert.Equal(2, all.Total);
        Assert.All(all.Items, item => Assert.NotEqual(Guid.Empty, item.EngagementId));

        var endpoint = all.Items.Single(item => item.Id == endpointId);
        Assert.Equal(hostId, endpoint.ParentAssetId);
        Assert.True(endpoint.EdgeCount > 0);

        var hosts = await SearchAsync(client, "type:host value:app.lab");
        Assert.Single(hosts.Items);
        Assert.Equal(hostId, hosts.Items[0].Id);

        var none = await SearchAsync(client, "value:other.example");
        Assert.Empty(none.Items);

        var other = Client("operator-b", tenantB);
        var otherAssets = await SearchAsync(other, string.Empty);
        Assert.Equal(2, otherAssets.Total);
        Assert.DoesNotContain(otherAssets.Items, item => item.EngagementId == engagementA);
    }

    private async Task SeedAsync(
        string tenantId,
        Guid engagementId,
        Guid hostId,
        Guid endpointId,
        string host)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        dbContext.GraphAssets.Add(new GraphAssetRecord
        {
            Id = hostId,
            TenantId = tenantId,
            EngagementId = engagementId,
            Type = AssetType.Host,
            Value = host,
            Source = "import",
            Provenance = "fixture",
            DiscoveredAtUtc = DateTimeOffset.UtcNow
        });
        dbContext.GraphAssets.Add(new GraphAssetRecord
        {
            Id = endpointId,
            TenantId = tenantId,
            EngagementId = engagementId,
            Type = AssetType.Endpoint,
            Value = $"https://{host}/login",
            Source = "import",
            Provenance = "fixture",
            DiscoveredAtUtc = DateTimeOffset.UtcNow
        });
        dbContext.GraphAssetEdges.Add(new GraphAssetEdgeRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EngagementId = engagementId,
            FromAssetId = hostId,
            ToAssetId = endpointId,
            Relationship = AssetRelationship.Contains,
            Provenance = "fixture"
        });
        await dbContext.SaveChangesAsync();
    }

    private static async Task<AssetSearchPage> SearchAsync(HttpClient client, string query)
    {
        var suffix = string.IsNullOrWhiteSpace(query) ? string.Empty : $"&q={Uri.EscapeDataString(query)}";
        var response = await client.GetAsync($"/api/governance/assets?page=1&pageSize=50{suffix}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AssetSearchPage>(JsonOptions))!;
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