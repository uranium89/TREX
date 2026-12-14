using System.Net;
using System.Text;

using Microsoft.Extensions.AI;

using Trex.Application.Llm;
using Trex.Infrastructure.Llm;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class PiChatClientTests
{
    [Fact]
    public async Task Completion_maps_messages_model_and_thinking_without_an_api_key()
    {
        string? capturedBody = null;
        string? capturedAuthorization = null;
        var handler = new StubHandler(request =>
        {
            capturedAuthorization = request.Headers.Authorization?.ToString();
            capturedBody = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return Json(
                HttpStatusCode.OK,
                """{"text":"assessment done","usage":{"inputTokens":7,"outputTokens":3,"totalTokens":10},"status":"Completed"}""");
        });
        using var bridge = new PiBridgeHttpClient(
            new PiBridgeOptions { Enabled = true, BaseUrl = "http://pi.test", AuthToken = "bridge-token" },
            handler);
        var client = new PiChatClient(bridge);

        var response = await client.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, "be governed"),
                new ChatMessage(ChatRole.User, "assess the target")
            ],
            new ChatOptions
            {
                ModelId = "pi-model",
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High }
            });

        Assert.Equal("Bearer bridge-token", capturedAuthorization);
        Assert.NotNull(capturedBody);
        using var body = System.Text.Json.JsonDocument.Parse(capturedBody);
        Assert.Equal("pi-model", body.RootElement.GetProperty("modelId").GetString());
        Assert.Equal("high", body.RootElement.GetProperty("thinkingMode").GetString());
        Assert.Equal("be governed", body.RootElement.GetProperty("systemPrompt").GetString());
        Assert.Contains("assess the target", body.RootElement.GetProperty("prompt").GetString());
        Assert.DoesNotContain("apiKey", capturedBody, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("assessment done", response.Text);
        Assert.Equal("pi-model", response.ModelId);
        Assert.Equal(7, response.Usage?.InputTokenCount);
        Assert.Equal(3, response.Usage?.OutputTokenCount);
        Assert.Equal(10, response.Usage?.TotalTokenCount);
    }

    [Fact]
    public async Task Disabled_bridge_reports_fail_closed_status_without_calling_out()
    {
        var calls = 0;
        var handler = new StubHandler(_ =>
        {
            calls++;
            return Json(HttpStatusCode.OK, "{}");
        });
        using var bridge = new PiBridgeHttpClient(new PiBridgeOptions(), handler);

        var status = await bridge.GetStatusAsync();

        Assert.False(status.Configured);
        Assert.False(status.Reachable);
        Assert.Empty(status.AvailableModels);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Health_and_models_are_mapped_without_leaking_the_token()
    {
        var handler = new StubHandler(request =>
            request.RequestUri!.AbsolutePath switch
            {
                "/health" => Json(
                    HttpStatusCode.OK,
                    """{"ok":true,"piAvailable":true,"piVersion":"1.2.3","authFilePresent":true,"authenticatedProviders":["openai"]}"""),
                "/v1/models" => Json(
                    HttpStatusCode.OK,
                    """{"models":[{"provider":"openai","modelId":"gpt-x","displayName":"GPT X","authenticated":true}]}"""),
                _ => Json(HttpStatusCode.NotFound, "{}")
            });
        using var bridge = new PiBridgeHttpClient(
            new PiBridgeOptions { Enabled = true, BaseUrl = "http://pi.test", AuthToken = "bridge-token" },
            handler);

        var status = await bridge.GetStatusAsync();

        Assert.True(status.Configured);
        Assert.True(status.Reachable);
        Assert.Equal("1.2.3", status.PiVersion);
        Assert.Equal(["openai"], status.AuthenticatedProviders);
        var model = Assert.Single(status.AvailableModels);
        Assert.Equal("gpt-x", model.ModelId);
        Assert.True(model.Authenticated);
        Assert.DoesNotContain("bridge-token", System.Text.Json.JsonSerializer.Serialize(status));
    }

    [Fact]
    public async Task Unreachable_bridge_returns_a_clean_diagnostic()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        using var bridge = new PiBridgeHttpClient(
            new PiBridgeOptions { Enabled = true, BaseUrl = "http://pi.test" },
            handler);

        var status = await bridge.GetStatusAsync();

        Assert.True(status.Configured);
        Assert.False(status.Reachable);
        Assert.NotNull(status.Diagnostic);
        Assert.DoesNotContain("connection refused", status.Diagnostic);
    }

    [Fact]
    public async Task Disabled_bridge_makes_pi_chat_client_throw_explicitly()
    {
        using var bridge = new PiBridgeHttpClient(new PiBridgeOptions(), new StubHandler(_ => Json(HttpStatusCode.OK, "{}")));
        var client = new PiChatClient(bridge);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]));
        Assert.Contains("disabled", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}