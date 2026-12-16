using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Extensions.AI;

namespace Trex.Application.Llm.Testing;

/// <summary>A scripted model response used by deterministic offline tests.</summary>
public sealed record MockResponse
{
    public string? Text { get; init; }

    public IReadOnlyList<MockToolCall> ToolCalls { get; init; } = [];

    public MockUsage? Usage { get; init; }

    public TimeSpan Delay { get; init; }

    public Exception? Failure { get; init; }

    public static MockResponse TextResponse(
        string text,
        MockUsage? usage = null,
        TimeSpan? delay = null) =>
        new() { Text = text, Usage = usage, Delay = delay ?? TimeSpan.Zero };

    public static MockResponse ToolCallResponse(
        MockToolCall toolCall,
        string? text = null,
        MockUsage? usage = null,
        TimeSpan? delay = null) =>
        new()
        {
            Text = text,
            ToolCalls = [toolCall],
            Usage = usage,
            Delay = delay ?? TimeSpan.Zero
        };

    public static MockResponse ToolCallsResponse(
        IReadOnlyList<MockToolCall> toolCalls,
        string? text = null,
        MockUsage? usage = null,
        TimeSpan? delay = null) =>
        new()
        {
            Text = text,
            ToolCalls = toolCalls,
            Usage = usage,
            Delay = delay ?? TimeSpan.Zero
        };

    public static MockResponse Failed(
        Exception failure,
        TimeSpan? delay = null) =>
        new() { Failure = failure, Delay = delay ?? TimeSpan.Zero };
}

public sealed record MockUsage(long InputTokens, long OutputTokens)
{
    public long TotalTokens => InputTokens + OutputTokens;
}

public sealed record MockToolCall(string CallId, string Name, string ArgumentsJson)
{
    public JsonElement Arguments => JsonDocument.Parse(ArgumentsJson).RootElement.Clone();
}

public sealed class UnexpectedMockRequestException(string message) : Exception(message);

/// <summary>
/// Deterministic, offline <see cref="IChatClient"/>. Scripted responses are consumed in order;
/// an unexpected request throws instead of returning a success-shaped default. This is for
/// tests and local lab flows only.
/// </summary>
public sealed class DeterministicMockChatClient : IChatClient
{
    private readonly IReadOnlyList<MockResponse> _script;
    private readonly Queue<MockResponse> _responses;
    private readonly List<IReadOnlyList<ChatMessage>> _requests = [];
    private readonly List<ChatOptions?> _requestOptions = [];
    private readonly object _gate = new();
    private readonly int _streamChunkSize;

    public DeterministicMockChatClient(
        IEnumerable<MockResponse> script,
        int streamChunkSize = 8)
    {
        _script = script.ToArray();
        _responses = new Queue<MockResponse>(_script);
        _streamChunkSize = Math.Max(1, streamChunkSize);
    }

    public IReadOnlyList<IReadOnlyList<ChatMessage>> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToArray();
            }
        }
    }

    /// <summary>Options passed with each request, in request order.</summary>
    public IReadOnlyList<ChatOptions?> RequestOptions
    {
        get
        {
            lock (_gate)
            {
                return _requestOptions.ToArray();
            }
        }
    }

    public int RemainingResponses
    {
        get
        {
            lock (_gate)
            {
                return _responses.Count;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _responses.Clear();
            foreach (var response in _script)
            {
                _responses.Enqueue(response);
            }

            _requests.Clear();
            _requestOptions.Clear();
        }
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = Dequeue(messages, options);
        await DelayAsync(response.Delay, cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(response);

        return BuildResponse(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = Dequeue(messages, options);
        await DelayAsync(response.Delay, cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(response);

        var text = response.Text ?? string.Empty;
        for (var offset = 0; offset < text.Length; offset += _streamChunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(
                ChatRole.Assistant,
                text.Substring(offset, Math.Min(_streamChunkSize, text.Length - offset)));
        }

        if (response.ToolCalls.Count > 0)
        {
            var update = new ChatResponseUpdate(ChatRole.Assistant, string.Empty);
            foreach (var toolCall in response.ToolCalls)
            {
                update.Contents.Add(new FunctionCallContent(
                    toolCall.CallId,
                    toolCall.Name,
                    JsonSerializer.Deserialize<Dictionary<string, object?>>(toolCall.ArgumentsJson) ?? []));
            }

            yield return update;
        }

        if (response.Usage is not null)
        {
            yield return new ChatResponseUpdate
            {
                Contents =
                [
                    new UsageContent(new UsageDetails
                    {
                        InputTokenCount = response.Usage.InputTokens,
                        OutputTokenCount = response.Usage.OutputTokens,
                        TotalTokenCount = response.Usage.TotalTokens
                    })
                ]
            };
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

    private MockResponse Dequeue(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var materialized = messages.ToArray();
        lock (_gate)
        {
            _requests.Add(materialized);
            _requestOptions.Add(options);
            if (_responses.Count == 0)
            {
                var last = materialized.LastOrDefault()?.Text ?? "<none>";
                throw new UnexpectedMockRequestException(
                    $"Mock LLM received an unexpected request with no scripted response. Last message: {last}");
            }

            return _responses.Dequeue();
        }
    }

    private static ChatResponse BuildResponse(MockResponse response)
    {
        var message = new ChatMessage(ChatRole.Assistant, response.Text ?? string.Empty);
        foreach (var toolCall in response.ToolCalls)
        {
            message.Contents.Add(new FunctionCallContent(
                toolCall.CallId,
                toolCall.Name,
                JsonSerializer.Deserialize<Dictionary<string, object?>>(toolCall.ArgumentsJson) ?? []));
        }

        return new ChatResponse(message)
        {
            Usage = response.Usage is null
                ? null
                : new UsageDetails
                {
                    InputTokenCount = response.Usage.InputTokens,
                    OutputTokenCount = response.Usage.OutputTokens,
                    TotalTokenCount = response.Usage.TotalTokens
                },
            ModelId = "deterministic-mock"
        };
    }

    private static void ThrowIfFailed(MockResponse response)
    {
        if (response.Failure is not null)
        {
            throw response.Failure;
        }
    }

    private static Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, cancellationToken);
    }
}