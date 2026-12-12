using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class TenantFilterApiTests(ApiFactory factory)
{
    [Fact]
    public async Task Query_filter_tracks_the_current_request_tenant()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var clientA = Client("operator-a", tenantA);
        var clientB = Client("operator-b", tenantB);

        await CreateEngagementAsync(clientA, "Tenant A engagement");
        await CreateEngagementAsync(clientB, "Tenant B engagement");

        using var scope = factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();

        tenant.SetTenant(tenantA);
        var rowsA = await dbContext.AuditEntries.AsNoTracking().ToListAsync();
        Assert.NotEmpty(rowsA);
        Assert.All(rowsA, row => Assert.Equal(tenantA, row.TenantId));

        tenant.SetTenant(tenantB);
        var rowsB = await dbContext.AuditEntries.AsNoTracking().ToListAsync();
        Assert.NotEmpty(rowsB);
        Assert.All(rowsB, row => Assert.Equal(tenantB, row.TenantId));
        Assert.DoesNotContain(rowsB, row => row.TenantId == tenantA);

        tenant.Clear();
    }

    private static async Task CreateEngagementAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements",
            new Trex.Application.Governance.Contracts.CreateEngagementRequest(name));
        response.EnsureSuccessStatusCode();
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