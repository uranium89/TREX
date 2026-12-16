using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Domain.Identity;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class AccountEndToEndTests(ApiFactory factory)
{
    private const string Password = "Trex-Harbor-Cobalt-9!";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Account_login_logout_and_role_enforcement_work_end_to_end()
    {
        var tenant = $"tenant-{Guid.NewGuid():N}";
        var email = $"e2e-{Guid.NewGuid():N}@example.com";
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
            await scope.ServiceProvider.GetRequiredService<AccountService>().CreateAsync(
                tenant,
                email,
                "E2E Operator",
                Password,
                [TrexRole.Operator],
                new Trex.Application.Engagements.ActorContext(
                    "bootstrap", Trex.Domain.Audit.AuditActorCategory.Human),
                "test");
        }

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });
        var login = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var engagements = await client.GetAsync("/api/governance/engagements");
        Assert.Equal(HttpStatusCode.OK, engagements.StatusCode);

        var accounts = await client.GetAsync("/api/identity/accounts");
        Assert.Equal(HttpStatusCode.Forbidden, accounts.StatusCode);

        var logout = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Signing_in_again_revokes_the_presented_session()
    {
        var tenant = $"tenant-{Guid.NewGuid():N}";
        var email = $"relogin-{Guid.NewGuid():N}@example.com";
        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
            await scope.ServiceProvider.GetRequiredService<AccountService>().CreateAsync(
                tenant,
                email,
                "Re-login Operator",
                Password,
                [TrexRole.Operator],
                new Trex.Application.Engagements.ActorContext(
                    "bootstrap", Trex.Domain.Audit.AuditActorCategory.Human),
                "test");
        }

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });
        var login = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var firstCookie = login.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith("trex_session=", StringComparison.Ordinal))
            .Split(';')[0];

        // The first session is valid before the second sign-in.
        var replayClient = factory.CreateClient();
        async Task<HttpStatusCode> ReplayAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/auth/me");
            request.Headers.Add("Cookie", firstCookie);
            return (await replayClient.SendAsync(request)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await ReplayAsync());

        var second = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await ReplayAsync());
    }
}