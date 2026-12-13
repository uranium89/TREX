using System.Net.Http.Json;
using System.Text.Json;

using BlazorBlueprint.Components;

using Trex.Web.Components;
using Trex.Web.Governance;
using Trex.Web.Services;

var builder = WebApplication.CreateBuilder(args);

var apiBaseAddress = builder.Configuration.GetValue("TrexApi:BaseAddress", "http://localhost:5202/")
    ?? "http://localhost:5202/";
var sessionCookieName = builder.Configuration.GetValue("TrexApi:SessionCookieName", "trex_session")
    ?? "trex_session";

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddBlazorBlueprintComponents();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<WebSessionCookieStore>();
builder.Services.AddTransient<ApiCookieForwardingHandler>();

builder.Services.AddHttpClient<GovernanceApiClient>(client =>
    {
        client.BaseAddress = new Uri(apiBaseAddress, UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .AddHttpMessageHandler<ApiCookieForwardingHandler>();

builder.Services.AddHttpClient<IdentityApiClient>(client =>
    {
        client.BaseAddress = new Uri(apiBaseAddress, UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .AddHttpMessageHandler<ApiCookieForwardingHandler>();

builder.Services.AddHttpClient("TrexApi", client =>
    {
        client.BaseAddress = new Uri(apiBaseAddress, UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .AddHttpMessageHandler<ApiCookieForwardingHandler>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapPost(
        "/login/exchange",
        async (HttpContext context, IHttpClientFactory clients) =>
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var idToken = form["idToken"].ToString();
            if (string.IsNullOrWhiteSpace(idToken))
            {
                return Results.Redirect("/login?error=Enter%20an%20ID%20token.");
            }

            var client = clients.CreateClient("TrexApi");
            using var response = await client.PostAsJsonAsync(
                "/auth/oidc/exchange",
                new { idToken },
                JsonSerializerOptions.Web,
                context.RequestAborted);

            if (!response.IsSuccessStatusCode)
            {
                var message = await ReadIdentityErrorAsync(response, context.RequestAborted);
                return Results.Redirect($"/login?error={Uri.EscapeDataString(message)}");
            }

            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                foreach (var cookie in cookies)
                {
                    if (!cookie.StartsWith($"{sessionCookieName}=", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var value = cookie.Split(';', 2)[0][(sessionCookieName.Length + 1)..];
                    context.Response.Cookies.Append(
                        sessionCookieName,
                        value,
                        new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = context.Request.IsHttps,
                            SameSite = SameSiteMode.Lax,
                            Path = "/",
                            IsEssential = true
                        });
                }
            }

            return Results.Redirect("/dashboard");
        })
    .DisableAntiforgery();

app.MapPost(
        "/login/account",
        async (HttpContext context, IHttpClientFactory clients) =>
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var email = form["email"].ToString();
            var password = form["password"].ToString();
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                return Results.Redirect("/login?error=Enter%20your%20email%20and%20password.");
            }

            var client = clients.CreateClient("TrexApi");
            using var response = await client.PostAsJsonAsync(
                "/auth/accounts/login",
                new { email, password },
                JsonSerializerOptions.Web,
                context.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                var message = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                    ? "Too many attempts. Try again later."
                    : await ReadIdentityErrorAsync(response, context.RequestAborted);
                return Results.Redirect($"/login?error={Uri.EscapeDataString(message)}");
            }

            RelaySessionCookie(context, response, sessionCookieName);
            return Results.Redirect("/dashboard");
        })
    .DisableAntiforgery();

app.MapPost(
        "/account/password/change",
        async (HttpContext context, IHttpClientFactory clients) =>
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var currentPassword = form["currentPassword"].ToString();
            var newPassword = form["newPassword"].ToString();
            var confirmPassword = form["confirmPassword"].ToString();
            if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            {
                return Results.Redirect(
                    "/account/password?error=New%20passwords%20do%20not%20match.");
            }

            var client = clients.CreateClient("TrexApi");
            using var response = await client.PostAsJsonAsync(
                "/auth/accounts/change-password",
                new { currentPassword, newPassword },
                JsonSerializerOptions.Web,
                context.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                var message = await ReadIdentityErrorAsync(response, context.RequestAborted);
                return Results.Redirect(
                    $"/account/password?error={Uri.EscapeDataString(message)}");
            }

            RelaySessionCookie(context, response, sessionCookieName);
            return Results.Redirect("/account/password?status=Password%20changed.");
        })
    .DisableAntiforgery();

app.MapPost(
        "/logout",
        async (HttpContext context, IHttpClientFactory clients) =>
        {
            var client = clients.CreateClient("TrexApi");
            using var response = await client.PostAsync(
                "/auth/logout", null, context.RequestAborted);
            context.Response.Cookies.Delete(sessionCookieName, new CookieOptions { Path = "/" });
            return Results.Redirect("/login");
        })
    .DisableAntiforgery();

app.MapGet(
    "/engagements/{id:guid}/report/{format}",
    async (
        Guid id,
        string format,
        GovernanceApiClient api,
        CancellationToken cancellationToken) =>
    {
        try
        {
            var document = await api.DownloadReportAsync(id, format, cancellationToken);
            return Results.File(document.Content, document.ContentType, document.FileName);
        }
        catch (GovernanceApiException exception)
        {
            return Results.Problem(
                title: "The report could not be generated.",
                detail: exception.Message,
                statusCode: (int)exception.StatusCode);
        }
    });

app.MapGet(
    "/engagements/{id:guid}/findings-export/{format}",
    async (
        Guid id,
        string format,
        GovernanceApiClient api,
        CancellationToken cancellationToken) =>
    {
        try
        {
            var document = await api.DownloadFindingsExportAsync(id, format, cancellationToken);
            return Results.File(document.Content, document.ContentType, document.FileName);
        }
        catch (GovernanceApiException exception)
        {
            return Results.Problem(
                title: "Findings export could not be generated.",
                detail: exception.Message,
                statusCode: (int)exception.StatusCode);
        }
    });

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

static void RelaySessionCookie(
    HttpContext context,
    HttpResponseMessage response,
    string sessionCookieName)
{
    if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
    {
        return;
    }

    foreach (var cookie in cookies)
    {
        if (!cookie.StartsWith($"{sessionCookieName}=", StringComparison.Ordinal))
        {
            continue;
        }

        var value = cookie.Split(';', 2)[0][(sessionCookieName.Length + 1)..];
        context.Response.Cookies.Append(
            sessionCookieName,
            value,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = "/",
                IsEssential = true
            });
    }
}

static async Task<string> ReadIdentityErrorAsync(
    HttpResponseMessage response,
    CancellationToken cancellationToken)
{
    try
    {
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        if (document.RootElement.TryGetProperty("detail", out var detail)
            && detail.ValueKind == JsonValueKind.String)
        {
            return detail.GetString() ?? "Sign-in failed.";
        }

        if (document.RootElement.TryGetProperty("title", out var title)
            && title.ValueKind == JsonValueKind.String)
        {
            return title.GetString() ?? "Sign-in failed.";
        }
    }
    catch (JsonException)
    {
        // Fall through.
    }

    return "Sign-in failed.";
}