using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc.Testing;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class IdentityApiTests(ApiFactory factory)
{
    [Fact]
    public async Task Admin_sign_in_enables_session_and_admin_capability()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });

        var exchange = await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = "admin-token" });
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);

        var me = await client.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var admin = await client.GetAsync("/api/identity/admin");
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
    }

    [Fact]
    public async Task An_operator_cannot_access_admin_endpoints()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = "operator-token" });

        var response = await client.GetAsync("/api/identity/admin");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_requests_are_rejected()
    {
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/identity/admin")).StatusCode);
    }

    [Fact]
    public async Task An_invalid_token_is_rejected()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/auth/oidc/exchange", new { idToken = "not-a-token" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_session()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = "auditor-token" });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/auth/logout", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/me")).StatusCode);
    }
}