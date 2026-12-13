using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Domain.Identity;
using Trex.Infrastructure.Identity;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class AccountLoginApiTests(ApiFactory factory)
{
    private const string Password = "Trex-Harbor-Cobalt-9!";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Successful_login_sets_session_and_me_returns_the_account()
    {
        var tenant = NewTenant();
        var email = $"login-{Guid.NewGuid():N}@example.com";
        var account = await CreateAccountAsync(tenant, email);
        var client = Client();

        var response = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var setCookie = response.Headers.GetValues("Set-Cookie").First();
        Assert.Contains("trex_session", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", await response.Content.ReadAsStringAsync());

        var me = await client.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.Equal(account.Id.ToString("D"), body.RootElement.GetProperty("subject").GetString());
        Assert.Equal(tenant, body.RootElement.GetProperty("tenantId").GetString());
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_share_one_response()
    {
        var tenant = NewTenant();
        var email = $"wrong-{Guid.NewGuid():N}@example.com";
        await CreateAccountAsync(tenant, email);
        var client = Client();

        var unknown = await client.PostAsJsonAsync(
            "/auth/accounts/login",
            new { email = $"missing-{Guid.NewGuid():N}@example.com", password = Password },
            JsonOptions);
        var wrong = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = "Wrong-Pass-9!" }, JsonOptions);

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(unknown.StatusCode, wrong.StatusCode);
        using var unknownBody = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync());
        using var wrongBody = JsonDocument.Parse(await wrong.Content.ReadAsStringAsync());
        Assert.Equal(
            unknownBody.RootElement.GetProperty("title").GetString(),
            wrongBody.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            unknownBody.RootElement.GetProperty("status").GetInt32(),
            wrongBody.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Disabled_account_returns_the_same_generic_401()
    {
        var tenant = NewTenant();
        var email = $"disabled-{Guid.NewGuid():N}@example.com";
        var account = await CreateAccountAsync(tenant, email);
        await MutateAccountAsync(tenant, account.Id, item => item.Disable(DateTimeOffset.UtcNow));

        var response = await Client().PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("disabled", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Five_failures_lock_the_account_and_correct_password_still_fails()
    {
        var tenant = NewTenant();
        var email = $"locked-{Guid.NewGuid():N}@example.com";
        await CreateAccountAsync(tenant, email);
        var client = Client();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var response = await client.PostAsJsonAsync(
                "/auth/accounts/login", new { email, password = "Wrong-Pass-9!" }, JsonOptions);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var correct = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
    }

    [Fact]
    public async Task Rapid_attempts_are_rate_limited()
    {
        var tenant = NewTenant();
        var email = $"rate-{Guid.NewGuid():N}@example.com";
        await CreateAccountAsync(tenant, email);
        var client = Client();
        HttpStatusCode status = HttpStatusCode.OK;

        for (var attempt = 0; attempt < 11; attempt++)
        {
            var response = await client.PostAsJsonAsync(
                "/auth/accounts/login", new { email, password = "Wrong-Pass-9!" }, JsonOptions);
            status = response.StatusCode;
            if (attempt < 10)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, status);
    }

    [Fact]
    public async Task Logout_revokes_the_session()
    {
        var tenant = NewTenant();
        var email = $"logout-{Guid.NewGuid():N}@example.com";
        await CreateAccountAsync(tenant, email);
        var client = Client();
        (await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions))
            .EnsureSuccessStatusCode();

        var logout = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Change_password_keeps_the_current_session_and_rotates_the_password()
    {
        var tenant = NewTenant();
        var email = $"change-{Guid.NewGuid():N}@example.com";
        await CreateAccountAsync(tenant, email);
        var client = Client();
        (await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions))
            .EnsureSuccessStatusCode();

        var wrong = await client.PostAsJsonAsync(
            "/auth/accounts/change-password",
            new { currentPassword = "Wrong-Pass-9!", newPassword = "Trex-Harbor-Cobalt-8!" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        var weak = await client.PostAsJsonAsync(
            "/auth/accounts/change-password",
            new { currentPassword = Password, newPassword = "short" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        var changed = await client.PostAsJsonAsync(
            "/auth/accounts/change-password",
            new { currentPassword = Password, newPassword = "Trex-Harbor-Cobalt-8!" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/me")).StatusCode);

        var oldLogin = await Client().PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        var newLogin = await Client().PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = "Trex-Harbor-Cobalt-8!" }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task Reset_token_is_single_use_and_changes_the_password()
    {
        var tenant = NewTenant();
        var email = $"reset-{Guid.NewGuid():N}@example.com";
        var account = await CreateAccountAsync(tenant, email);
        var token = await IssueResetTokenAsync(tenant, account.Id);

        var reset = await Client().PostAsJsonAsync(
            "/auth/accounts/reset-password",
            new { token, newPassword = "Trex-Harbor-Cobalt-8!" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        var oldLogin = await Client().PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        var newLogin = await Client().PostAsJsonAsync(
            "/auth/accounts/login", new { email, password = "Trex-Harbor-Cobalt-8!" }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);

        var replay = await Client().PostAsJsonAsync(
            "/auth/accounts/reset-password",
            new { token, newPassword = "Trex-Harbor-Cobalt-7!" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    [Fact]
    public async Task Local_login_can_be_disabled_without_affecting_oidc()
    {
        using var disabled = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Auth:LocalAccountsEnabled", "false"));
        var client = disabled.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });

        var login = await client.PostAsJsonAsync(
            "/auth/accounts/login", new { email = "any@example.com", password = Password }, JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);

        var oidc = await client.PostAsJsonAsync("/auth/oidc/exchange", new { idToken = "admin-token" });
        Assert.Equal(HttpStatusCode.OK, oidc.StatusCode);
    }

    private async Task<string> IssueResetTokenAsync(string tenant, Guid accountId)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        var (token, _) = await scope.ServiceProvider.GetRequiredService<AccountService>()
            .IssuePasswordResetAsync(
                tenant, accountId,
                new Trex.Application.Engagements.ActorContext(
                    "admin-1", Trex.Domain.Audit.AuditActorCategory.Human),
                "test-reset");
        return token;
    }

    private async Task<Account> CreateAccountAsync(string tenant, string email)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        return await scope.ServiceProvider.GetRequiredService<AccountService>().CreateAsync(
            tenant,
            email,
            "Login Test",
            Password,
            [TrexRole.Operator],
            new Trex.Application.Engagements.ActorContext(
                "admin-1", Trex.Domain.Audit.AuditActorCategory.Human),
            "test");
    }

    private async Task MutateAccountAsync(string tenant, Guid id, Func<Account, Account> mutate)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        var repository = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var account = await repository.FindAsync(tenant, id)
            ?? throw new InvalidOperationException("Account missing.");
        var expected = account.Revision;
        mutate(account);
        await repository.SaveAsync(account, expected);
    }

    private HttpClient Client() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";
}