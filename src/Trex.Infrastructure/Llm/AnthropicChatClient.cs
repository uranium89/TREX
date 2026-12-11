using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.AI;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// Anthropic Messages API adapter. Streaming is exposed through the same <see cref="IChatClient"/>
/// contract; this adapter currently yields the completed response as one stream update so
/// application behavior remains deterministic while incremental SSE can be added later.
/// </summary>
public sealed class AnthropicChatClient : IChatClient
{
    private readonly HttpClient _http;
    private readonly LlmProviderOptions _options;
    private readonly Uri _endpoint;

    public AnthropicChatClient(HttpClient http, LlmProviderOptions options)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _endpoint = new Uri($"{(_options.BaseAddress ?? "https://api.anthropic.com").TrimEnd('/')}/v1/messages");
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var payload = BuildPayload(messages, options);
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("x-api-key", _options.ApiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new LlmProviderHttpException((int)response.StatusCode, body);
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseResponse(json, options?.ModelId ?? _options.Model);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        var update = new ChatResponseUpdate(ChatRole.Assistant, response.Text);
        if (response.Usage is not null)
        {
            update.Contents.Add(new UsageContent(response.Usage));
        }

        yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }

    private string BuildPayload(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var system = string.Join(
            "\n\n",
            messages.Where(message => message.Role == ChatRole.System).Select(message => message.Text));
        var conversation = new JsonArray();
        foreach (var message in messages.Where(message => message.Role != ChatRole.System))
        {
            conversation.Add(new JsonObject
            {
                ["role"] = message.Role == ChatRole.Assistant ? "assistant" : "user",
                ["content"] = message.Text
            });
        }

        var payload = new JsonObject
        {
            ["model"] = options?.ModelId ?? _options.Model ?? "claude-3-5-sonnet-latest",
            ["max_tokens"] = options?.MaxOutputTokens ?? 1024,
            ["messages"] = conversation
        };

        if (!string.IsNullOrWhiteSpace(system))
        {
            payload["system"] = system;
        }

        if (options?.Temperature is { } temperature)
        {
            payload["temperature"] = temperature;
        }

        if (options?.Tools is { Count: > 0 })
        {
            var tools = new JsonArray();
            foreach (var tool in options.Tools.OfType<AIFunctionDeclaration>())
            {
                tools.Add(new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["input_schema"] = JsonNode.Parse(tool.JsonSchema.GetRawText())
                });
            }

            payload["tools"] = tools;
        }

        return payload.ToJsonString();
    }

    private static ChatResponse ParseResponse(string json, string? requestedModel)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var text = new StringBuilder();
        var message = new ChatMessage(ChatRole.Assistant, string.Empty);
        if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in content.EnumerateArray())
            {
                var type = block.GetProperty("type").GetString();
                if (type == "text")
                {
                    text.Append(block.GetProperty("text").GetString());
                }
                else if (type == "tool_use")
                {
                    var arguments = block.TryGetProperty("input", out var input)
                        ? JsonSerializer.Deserialize<Dictionary<string, object?>>(input.GetRawText()) ?? []
                        : [];
                    message.Contents.Add(new FunctionCallContent(
                        block.GetProperty("id").GetString() ?? string.Empty,
                        block.GetProperty("name").GetString() ?? string.Empty,
                        arguments));
                }
            }
        }

        if (text.Length > 0)
        {
            message.Contents.Insert(0, new TextContent(text.ToString()));
        }

        var response = new ChatResponse(message)
        {
            ModelId = root.TryGetProperty("model", out var model) ? model.GetString() : requestedModel,
            FinishReason = root.TryGetProperty("stop_reason", out var stop) && stop.ValueKind == JsonValueKind.String
                ? new ChatFinishReason(stop.GetString() ?? "stop")
                : null
        };

        if (root.TryGetProperty("usage", out var usage))
        {
            var input = GetLong(usage, "input_tokens");
            var output = GetLong(usage, "output_tokens");
            response.Usage = new UsageDetails
            {
                InputTokenCount = input,
                OutputTokenCount = output,
                TotalTokenCount = input is null && output is null ? null : (input ?? 0) + (output ?? 0)
            };
        }

        return response;
    }

    private static long? GetLong(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;
}