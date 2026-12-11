using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.AI;

using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// OpenAI-compatible chat adapter, used for OpenAI, OpenAI-compatible endpoints, Ollama, and
/// Azure OpenAI. Provider payloads never leave this layer; callers see only <see cref="IChatClient"/>.
/// </summary>
public sealed class OpenAiCompatibleChatClient : IChatClient
{
    private readonly HttpClient _http;
    private readonly LlmProviderOptions _options;
    private readonly Uri _endpoint;
    private readonly bool _azure;

    public OpenAiCompatibleChatClient(HttpClient http, LlmProviderOptions options, bool azure)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _azure = azure;
        _endpoint = BuildEndpoint(options, azure);
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(messages, options, stream: false, cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseResponse(json, options?.ModelId ?? _options.Model);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(messages, options, stream: true, cancellationToken)
            .ConfigureAwait(false);

        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                yield break;
            }

            if (!line.StartsWith("data: ", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line[6..].Trim();
            if (data == "[DONE]")
            {
                yield break;
            }

            var update = ParseStreamUpdate(data);
            if (update is not null)
            {
                yield return update;
            }
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }

    private async Task<HttpResponseMessage> SendAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        bool stream,
        CancellationToken cancellationToken)
    {
        var payload = BuildPayload(messages, options, stream);
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            if (_azure)
            {
                request.Headers.TryAddWithoutValidation("api-key", _options.ApiKey);
            }
            else
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            }
        }

        var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new LlmProviderHttpException(status, body);
        }

        return response;
    }

    private string BuildPayload(IEnumerable<ChatMessage> messages, ChatOptions? options, bool stream)
    {
        var payload = new JsonObject
        {
            ["model"] = options?.ModelId ?? _options.Model ?? (_azure ? _options.Deployment : "gpt-4o-mini"),
            ["stream"] = stream
        };

        if (options?.Temperature is { } temperature)
        {
            payload["temperature"] = temperature;
        }

        if (options?.MaxOutputTokens is { } maxTokens)
        {
            payload["max_tokens"] = maxTokens;
        }

        var messageArray = new JsonArray();
        foreach (var message in messages)
        {
            messageArray.Add(new JsonObject
            {
                ["role"] = MapRole(message.Role),
                ["content"] = message.Text
            });
        }

        payload["messages"] = messageArray;

        if (options?.Tools is { Count: > 0 })
        {
            var tools = new JsonArray();
            foreach (var tool in options.Tools.OfType<AIFunctionDeclaration>())
            {
                tools.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["parameters"] = JsonNode.Parse(tool.JsonSchema.GetRawText())
                    }
                });
            }

            payload["tools"] = tools;
        }

        if (options?.ResponseFormat is ChatResponseFormatJson jsonFormat)
        {
            payload["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = jsonFormat.SchemaName ?? "trex_response",
                    ["description"] = jsonFormat.SchemaDescription,
                    ["schema"] = jsonFormat.Schema is null
                        ? new JsonObject { ["type"] = "object" }
                        : JsonNode.Parse(jsonFormat.Schema.Value.GetRawText()),
                    ["strict"] = true
                }
            };
        }

        return payload.ToJsonString();
    }

    private static ChatResponse ParseResponse(string json, string? requestedModel)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            throw new LlmResponseFormatException("Provider returned no choices.");
        }

        var choice = choices[0];
        var message = choice.GetProperty("message");
        var text = message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
            ? content.GetString() ?? string.Empty
            : string.Empty;

        var chatMessage = new ChatMessage(ChatRole.Assistant, text);
        if (message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
        {
            foreach (var call in toolCalls.EnumerateArray())
            {
                var function = call.GetProperty("function");
                var arguments = ParseArguments(function.GetProperty("arguments").GetString());
                chatMessage.Contents.Add(new FunctionCallContent(
                    call.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty,
                    function.GetProperty("name").GetString() ?? string.Empty,
                    arguments));
            }
        }

        var response = new ChatResponse(chatMessage)
        {
            ModelId = root.TryGetProperty("model", out var model) ? model.GetString() : requestedModel,
            FinishReason = choice.TryGetProperty("finish_reason", out var finish)
                ? new ChatFinishReason(finish.GetString() ?? "stop")
                : null
        };

        if (root.TryGetProperty("usage", out var usage))
        {
            response.Usage = new UsageDetails
            {
                InputTokenCount = GetLong(usage, "prompt_tokens"),
                OutputTokenCount = GetLong(usage, "completion_tokens"),
                TotalTokenCount = GetLong(usage, "total_tokens")
            };
        }

        return response;
    }

    private static ChatResponseUpdate? ParseStreamUpdate(string data)
    {
        using var document = JsonDocument.Parse(data);
        var root = document.RootElement;
        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            return null;
        }

        var choice = choices[0];
        if (!choice.TryGetProperty("delta", out var delta))
        {
            return null;
        }

        var text = delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
            ? content.GetString() ?? string.Empty
            : string.Empty;
        var update = new ChatResponseUpdate(ChatRole.Assistant, text);
        if (delta.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
        {
            foreach (var call in toolCalls.EnumerateArray())
            {
                if (!call.TryGetProperty("function", out var function)
                    || !function.TryGetProperty("name", out var name))
                {
                    continue;
                }

                var arguments = function.TryGetProperty("arguments", out var args)
                    ? ParseArguments(args.GetString())
                    : new Dictionary<string, object?>();
                update.Contents.Add(new FunctionCallContent(
                    call.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty,
                    name.GetString() ?? string.Empty,
                    arguments));
            }
        }

        if (choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String)
        {
            update.FinishReason = new ChatFinishReason(finish.GetString() ?? "stop");
        }

        return update;
    }

    private static Dictionary<string, object?> ParseArguments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new LlmResponseFormatException("Tool arguments must be a JSON object.");
        }

        return document.RootElement
            .EnumerateObject()
            .ToDictionary(property => property.Name, property => (object?)property.Value.Clone());
    }

    private static long? GetLong(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;

    private static string MapRole(ChatRole role) =>
        role == ChatRole.System ? "system"
        : role == ChatRole.Assistant ? "assistant"
        : role == ChatRole.Tool ? "tool"
        : "user";

    private static Uri BuildEndpoint(LlmProviderOptions options, bool azure)
    {
        var type = options.Type.Trim().ToLowerInvariant();
        var baseAddress = options.BaseAddress
            ?? type switch
            {
                "ollama" => "http://localhost:11434/v1",
                _ => "https://api.openai.com/v1"
            };

        var root = baseAddress.TrimEnd('/');
        if (azure)
        {
            var deployment = options.Deployment ?? options.Model
                ?? throw new InvalidOperationException("Azure OpenAI requires Llm:Providers:<name>:Deployment.");
            var apiVersion = options.ApiVersion ?? "2024-10-21";
            return new Uri($"{root}/openai/deployments/{deployment}/chat/completions?api-version={apiVersion}");
        }

        return new Uri(root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{root}/chat/completions"
            : $"{root}/v1/chat/completions");
    }
}

public sealed class LlmProviderHttpException(int statusCode, string body)
    : Exception($"LLM provider returned HTTP {statusCode}.")
{
    public int StatusCode { get; } = statusCode;

    public string Body { get; } = body.Length > 2000 ? body[..2000] : body;
}