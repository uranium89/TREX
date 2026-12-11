using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;

using Trex.Infrastructure.Llm;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class LlmAdapterTests
{
    [Fact]
    public async Task OpenAi_compatible_adapter_parses_text_tools_and_usage()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, """
            {
              "model": "gpt-test",
              "choices": [{
                "message": {
                  "content": "hello",
                  "tool_calls": [{
                    "id": "call-1",
                    "function": { "name": "http.get", "arguments": "{\"url\":\"https://lab.example\"}" }
                  }]
                },
                "finish_reason": "tool_calls"
              }],
              "usage": { "prompt_tokens": 12, "completion_tokens": 7, "total_tokens": 19 }
            }
            """));
        var client = new OpenAiCompatibleChatClient(
            new HttpClient(handler),
            new LlmProviderOptions { Type = "openai", BaseAddress = "http://localhost/v1", ApiKey = "test" },
            azure: false);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);

        Assert.Equal("hello", response.Text);
        Assert.Equal(12, response.Usage!.InputTokenCount);
        Assert.Equal(7, response.Usage.OutputTokenCount);
        Assert.Single(response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());
        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task OpenAi_compatible_adapter_streams_sse_updates()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "data: {\"choices\":[{\"delta\":{\"content\":\"he\"}}]}\n\n"
                + "data: {\"choices\":[{\"delta\":{\"content\":\"llo\"}}]}\n\n"
                + "data: [DONE]\n\n",
                Encoding.UTF8,
                "text/event-stream")
        });
        var client = new OpenAiCompatibleChatClient(
            new HttpClient(handler),
            new LlmProviderOptions { BaseAddress = "http://localhost/v1" },
            azure: false);

        var updates = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
        {
            updates.Add(update.Text ?? string.Empty);
        }

        Assert.Equal(["he", "llo"], updates);
    }

    [Fact]
    public async Task OpenAi_compatible_provider_error_is_explicit()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("rate limited")
        });
        var client = new OpenAiCompatibleChatClient(
            new HttpClient(handler),
            new LlmProviderOptions { BaseAddress = "http://localhost/v1" },
            azure: false);

        var exception = await Assert.ThrowsAsync<LlmProviderHttpException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));

        Assert.Equal(429, exception.StatusCode);
        Assert.Contains("rate limited", exception.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anthropic_adapter_parses_text_tool_calls_and_usage()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, """
            {
              "model": "claude-test",
              "content": [
                { "type": "text", "text": "hello" },
                { "type": "tool_use", "id": "tool-1", "name": "http.get", "input": { "url": "https://lab.example" } }
              ],
              "stop_reason": "tool_use",
              "usage": { "input_tokens": 9, "output_tokens": 4 }
            }
            """));
        var client = new AnthropicChatClient(
            new HttpClient(handler),
            new LlmProviderOptions { Type = "anthropic", ApiKey = "test", Model = "claude-test" });

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);

        Assert.Equal("hello", response.Text);
        Assert.Equal(9, response.Usage!.InputTokenCount);
        Assert.Equal(13, response.Usage.TotalTokenCount);
        Assert.Single(response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());
        Assert.Equal("test", handler.Request!.Headers.GetValues("x-api-key").Single());
    }

    [Fact]
    public async Task Azure_adapter_uses_deployment_path_and_api_key_header()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, """
            { "choices": [{ "message": { "content": "ok" } }] }
            """));
        var client = new OpenAiCompatibleChatClient(
            new HttpClient(handler),
            new LlmProviderOptions
            {
                Type = "azure-openai",
                BaseAddress = "https://example.openai.azure.com",
                Deployment = "trex",
                ApiVersion = "2024-10-21",
                ApiKey = "secret"
            },
            azure: true);

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);

        Assert.Contains("/openai/deployments/trex/chat/completions", handler.Request!.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal("secret", handler.Request.Headers.GetValues("api-key").Single());
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(response(request));
        }
    }
}