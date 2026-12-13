using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

using BlazorBlueprint.Components;

using Bunit;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Trex.Web.Governance;
using Trex.Web.Services;

namespace Trex.Web.Tests;

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(responder(request));
    }

    public static HttpResponseMessage JsonResponse(
        object payload,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
                Encoding.UTF8,
                "application/json")
        };
}

internal static class TestWebContextExtensions
{
    public static StubHttpMessageHandler AddTrexWebTestServices(
        this BunitContext context,
        Func<HttpRequestMessage, HttpResponseMessage>? responder = null,
        IReadOnlyDictionary<string, string?>? configValues = null)
    {
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues ?? new Dictionary<string, string?>())
            .Build();

        var handler = new StubHttpMessageHandler(responder ?? DefaultResponder);
        var apiHttp = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:5202/", UriKind.Absolute)
        };
        var identityHttp = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:5202/", UriKind.Absolute)
        };

        context.Services.AddSingleton<IConfiguration>(configuration);
        context.Services.AddBlazorBlueprintComponents();
        context.Services.AddSingleton(new GovernanceApiClient(apiHttp, configuration));
        context.Services.AddSingleton(new IdentityApiClient(identityHttp));

        return handler;
    }

    private static HttpResponseMessage DefaultResponder(HttpRequestMessage request)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        return path switch
        {
            "/api/governance/approvals/pending-count" =>
                StubHttpMessageHandler.JsonResponse(new { pendingCount = 0 }),
            "/auth/me" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        };
    }
}