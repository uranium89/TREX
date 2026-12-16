using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class SpaBoundaryTests(ApiFactory factory)
{
    [Fact]
    public async Task Auth_config_reports_flags_without_authentication_or_secrets()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/auth/config");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.GetProperty("localAccountsEnabled").GetBoolean());
        Assert.False(document.RootElement.GetProperty("oidcEnabled").GetBoolean());

        // The test host enables the header fallback explicitly (see ApiFactory).
        Assert.True(document.RootElement.GetProperty("headerFallbackEnabled").GetBoolean());
        Assert.DoesNotContain("://", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cors_headers_are_omitted_when_no_origins_are_configured()
    {
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/auth/config");
        request.Headers.Add("Origin", "https://spa.example");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Cookie_mutations_with_a_foreign_origin_are_rejected()
    {
        var client = factory.CreateClient();

        using var foreign = LogoutRequest("https://evil.example");
        var rejected = await client.SendAsync(foreign);

        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            "Cross-origin request rejected.",
            problem.GetProperty("title").GetString());

        // Without the ambient-cookie credential the guard does not apply (machine clients).
        using var anonymous = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        anonymous.Headers.Add("Origin", "https://evil.example");
        var allowed = await client.SendAsync(anonymous);

        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
    }

    [Fact]
    public async Task Same_host_origin_with_a_tls_terminated_scheme_passes_the_guard()
    {
        var client = factory.CreateClient();

        // Behind a TLS-terminating proxy the browser sends an https origin while Kestrel
        // sees http; host and port are what identify the site.
        using var request = LogoutRequest("https://localhost");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Bearer_header_does_not_exempt_a_cookie_request_from_the_guard()
    {
        var client = factory.CreateClient();

        using var request = LogoutRequest("https://evil.example");
        request.Headers.Add("Authorization", "Bearer junk");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static HttpRequestMessage LogoutRequest(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        request.Headers.Add("Cookie", "trex_session=test-token");
        request.Headers.Add("Origin", origin);
        return request;
    }
}

/// <summary>
/// Hosts a second API instance with <c>Cors:AllowedOrigins</c> configured to verify
/// allowlisted-origin CORS behaviour that cannot run against the shared, unconfigured host.
/// </summary>
public sealed class SpaBoundaryCorsTests : IAsyncLifetime, IDisposable
{
    private readonly ApiFactory _factory = new(new Dictionary<string, string>
    {
        ["Cors:AllowedOrigins:0"] = "https://spa.example"
    });

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    // Disposal happens asynchronously through IAsyncLifetime above.
    public void Dispose()
    {
    }

    [Fact]
    public async Task Configured_origin_receives_credentialed_cors_headers()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/auth/config");
        request.Headers.Add("Origin", "https://spa.example");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "https://spa.example",
            response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(
            "true",
            response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
    }

    [Fact]
    public async Task Unconfigured_origin_receives_no_cors_headers()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/auth/config");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Cookie_mutation_from_the_configured_origin_passes_the_guard()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        request.Headers.Add("Cookie", "trex_session=test-token");
        request.Headers.Add("Origin", "https://spa.example");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Exposed_headers_include_content_disposition()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/auth/config");
        request.Headers.Add("Origin", "https://spa.example");

        var response = await client.SendAsync(request);

        Assert.Contains(
            "Content-Disposition",
            response.Headers.GetValues("Access-Control-Expose-Headers").Single(),
            StringComparison.OrdinalIgnoreCase);
    }
}