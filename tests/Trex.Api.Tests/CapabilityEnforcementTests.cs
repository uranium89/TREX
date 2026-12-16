using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc.Testing;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class CapabilityEnforcementTests(ApiFactory factory)
{
    [Fact]
    public async Task Auditor_cannot_reach_privileged_mutations_or_platform_logs()
    {
        var auditor = await SignInAsync("auditor-token");
        var approvalId = Guid.NewGuid();
        var findingId = Guid.NewGuid();

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await auditor.GetAsync("/api/system/logs")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await auditor.PostAsJsonAsync(
                $"/api/governance/approvals/{approvalId}/approve", new { })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await auditor.PostAsJsonAsync(
                "/api/governance/stop/global", new { reason = "test" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await auditor.PostAsJsonAsync(
                $"/api/governance/findings/{findingId}/verify", new { })).StatusCode);
    }

    [Fact]
    public async Task Administrator_can_read_platform_logs()
    {
        var admin = await SignInAsync("admin-token");

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/system/logs")).StatusCode);
    }

    private async Task<HttpClient> SignInAsync(string token)
    {
        var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions { HandleCookies = true });
        var response = await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = token });
        response.EnsureSuccessStatusCode();
        return client;
    }
}