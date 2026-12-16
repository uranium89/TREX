using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Domain.Audit;
using Trex.Domain.Identity;

namespace Trex.Api.Tests;

/// <summary>
/// Hosts an API instance with the development header fallback explicitly disabled to verify
/// that identity headers never decide the tenant (TREX-REV-14).
/// </summary>
public sealed class TenantHeaderTrustTests : IAsyncLifetime, IDisposable
{
    private const string Password = "Trex-Harbor-Cobalt-9!";

    private readonly ApiFactory _factory = new(new Dictionary<string, string>
    {
        ["Auth:AllowHeaderFallback"] = "false"
    });

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    // Disposal happens asynchronously through IAsyncLifetime above.
    public void Dispose()
    {
    }

    [Fact]
    public async Task Identity_headers_are_ignored_when_the_fallback_is_off()
    {
        var tenant = $"tenant-{Guid.NewGuid():N}";
        var email = $"headers-{Guid.NewGuid():N}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
            await scope.ServiceProvider.GetRequiredService<AccountService>().CreateAsync(
                tenant,
                email,
                "Header Test",
                Password,
                [TrexRole.Operator],
                new ActorContext("bootstrap", AuditActorCategory.Human),
                "test");
        }

        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/accounts/login")
        {
            Content = JsonContent.Create(new { email, password = Password })
        };
        request.Headers.Add("X-Actor-Id", "attacker");
        request.Headers.Add("X-Tenant-Id", "nonexistent-tenant");
        request.Headers.Add("Origin", "http://localhost");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}