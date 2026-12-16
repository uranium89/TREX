using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Domain.Identity;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class AccountAdminApiTests(ApiFactory factory)
{
    private const string Password = "Trex-Harbor-Cobalt-9!";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] OperatorRole = ["Operator"];
    private static readonly string[] OperatorReviewerRoles = ["Operator", "Reviewer"];
    private static readonly string[] AdminRole = ["Admin"];
    private static readonly string[] UnknownRole = ["Wizard"];

    [Fact]
    public async Task Admin_can_create_list_and_manage_an_account()
    {
        var admin = await AdminClientAsync();
        var email = $"managed-{Guid.NewGuid():N}@example.com";

        var created = await PostAsync<AccountListItem>(
            admin, "/api/identity/accounts",
            new { email, displayName = "Managed User", password = Password, roles = OperatorRole });
        Assert.Equal(email, created.Email);
        Assert.Contains("Operator", created.Roles);
        Assert.DoesNotContain(Password, JsonSerializer.Serialize(created));

        var list = await GetAsync<List<AccountListItem>>(admin, "/api/identity/accounts");
        Assert.Contains(list, account => account.Id == created.Id);

        var roles = await PutAsync<AccountListItem>(
            admin, $"/api/identity/accounts/{created.Id}/roles",
            new { roles = OperatorReviewerRoles });
        Assert.Contains("Reviewer", roles.Roles);

        var reset = await PostAsync<IssuedResetTokenView>(
            admin, $"/api/identity/accounts/{created.Id}/reset-token", new { });
        Assert.False(string.IsNullOrWhiteSpace(reset.Token));

        var disable = await PostAsync<AccountListItem>(
            admin, $"/api/identity/accounts/{created.Id}/disable", new { });
        Assert.Equal("Disabled", disable.Status);
        var enable = await PostAsync<AccountListItem>(
            admin, $"/api/identity/accounts/{created.Id}/enable", new { });
        Assert.Equal("Active", enable.Status);
    }

    [Fact]
    public async Task Operator_cannot_use_admin_account_endpoints()
    {
        var operatorClient = await SignInAsync("operator-token");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await operatorClient.GetAsync("/api/identity/accounts")).StatusCode);
        var create = await operatorClient.PostAsJsonAsync(
            "/api/identity/accounts",
            new { email = "x@example.com", displayName = "X", password = Password, roles = OperatorRole },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Unknown_role_is_a_structured_validation_error()
    {
        var admin = await AdminClientAsync();

        var response = await admin.PostAsJsonAsync(
            "/api/identity/accounts",
            new
            {
                email = $"role-{Guid.NewGuid():N}@example.com",
                displayName = "Bad Role",
                password = Password,
                roles = UnknownRole
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = problem.RootElement.GetProperty("errors").GetProperty("roles");
        Assert.Contains("Wizard", errors[0].GetString());
        Assert.Contains("Operator", errors[0].GetString());
    }

    [Fact]
    public async Task Cross_tenant_account_id_returns_not_found()
    {
        var admin = await AdminClientAsync();
        var otherAccount = await CreateAccountAsync($"other-{Guid.NewGuid():N}", "tenant-b");

        var response = await admin.PutAsJsonAsync(
            $"/api/identity/accounts/{otherAccount.Id}/roles",
            new { roles = OperatorRole },
            JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Last_admin_cannot_be_disabled()
    {
        var admin = await AdminClientAsync();
        var lastAdmin = await PostAsync<AccountListItem>(
            admin, "/api/identity/accounts",
            new
            {
                email = $"last-admin-{Guid.NewGuid():N}@example.com",
                displayName = "Last Admin",
                password = Password,
                roles = AdminRole
            });

        var disabled = await admin.PostAsJsonAsync(
            $"/api/identity/accounts/{lastAdmin.Id}/disable", new { }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, disabled.StatusCode);

        await PostAsync<AccountListItem>(
            admin, "/api/identity/accounts",
            new
            {
                email = $"second-admin-{Guid.NewGuid():N}@example.com",
                displayName = "Second Admin",
                password = Password,
                roles = AdminRole
            });
        var nowAllowed = await admin.PostAsJsonAsync(
            $"/api/identity/accounts/{lastAdmin.Id}/disable", new { }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, nowAllowed.StatusCode);
    }

    [Fact]
    public async Task Disable_revokes_sessions_and_unlock_clears_lockout()
    {
        var admin = await AdminClientAsync();
        var email = $"session-{Guid.NewGuid():N}@example.com";
        var account = await PostAsync<AccountListItem>(
            admin, "/api/identity/accounts",
            new { email, displayName = "Session User", password = Password, roles = OperatorRole });

        var userClient = Client();
        (await userClient.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await userClient.GetAsync("/auth/me")).StatusCode);

        await PostAsync<AccountListItem>(
            admin, $"/api/identity/accounts/{account.Id}/disable", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, (await userClient.GetAsync("/auth/me")).StatusCode);

        await PostAsync<AccountListItem>(
            admin, $"/api/identity/accounts/{account.Id}/enable", new { });
        for (var i = 0; i < 5; i++)
        {
            await Client().PostAsJsonAsync(
                "/auth/accounts/login", new { email, password = "Wrong-Pass-9!" }, JsonOptions);
        }

        await PostAsync<AccountListItem>(
            admin, $"/api/identity/accounts/{account.Id}/unlock", new { });
        var login = await Client().PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private async Task<Domain.Identity.Account> CreateAccountAsync(string email, string tenant)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        return await scope.ServiceProvider.GetRequiredService<AccountService>().CreateAsync(
            tenant, email, "Other Tenant", Password, [TrexRole.Operator],
            new Trex.Application.Engagements.ActorContext(
                "admin-2", Trex.Domain.Audit.AuditActorCategory.Human),
            "test");
    }

    private async Task<HttpClient> AdminClientAsync() => await SignInAsync("admin-token");

    private async Task<HttpClient> SignInAsync(string token)
    {
        var client = Client();
        (await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = token }))
            .EnsureSuccessStatusCode();
        return client;
    }

    private HttpClient Client() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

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
}