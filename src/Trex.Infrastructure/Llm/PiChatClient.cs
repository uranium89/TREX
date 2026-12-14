using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;

using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// <see cref="IChatClient"/> backed by the Pi harness bridge. Requests carry no provider API
/// key: Pi uses the operator's authenticated session. Failures surface as a single explicit
/// <see cref="InvalidOperationException"/> so callers fail closed without seeing bridge detail.
/// </summary>
public sealed class PiChatClient(PiBridgeHttpClient bridge) : IChatClient
{
    private readonly PiBridgeHttpClient _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var (systemPrompt, prompt) = MapMessages(messages, options);

        PiBridgeCompletionResult result;
        try
        {
            result = await _bridge
                .CompleteAsync(
                    new PiBridgeCompletionRequest(
                        prompt,
                        systemPrompt,
                        options?.ModelId,
                        MapThinking(options),
                        TimeoutSeconds: null),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Pi harness request timed out.");
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException("Pi harness is unavailable.", exception);
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, result.Text))
        {
            ModelId = options?.ModelId,
            Usage = new UsageDetails
            {
                InputTokenCount = result.Usage.InputTokens,
                OutputTokenCount = result.Usage.OutputTokens,
                TotalTokenCount = result.Usage.TotalTokens
            }
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken)
            .ConfigureAwait(false);
        foreach (var message in response.Messages)
        {
            yield return new ChatResponseUpdate(message.Role, message.Text);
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

    private static (string? SystemPrompt, string Prompt) MapMessages(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options)
    {
        var list = messages.ToArray();
        var systemParts = list
            .Where(message => message.Role == ChatRole.System)
            .Select(message => message.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            systemParts.Insert(0, options.Instructions);
        }

        var prompt = string.Join(
            "\n",
            list.Where(message => message.Role != ChatRole.System)
                .Select(message => $"{message.Role.Value}: {message.Text}"));
        return (systemParts.Count == 0 ? null : string.Join("\n", systemParts), prompt);
    }

    private static string? MapThinking(ChatOptions? options) => options?.Reasoning?.Effort switch
    {
        null => null,
        ReasoningEffort.None => "off",
        ReasoningEffort.Low => "low",
        ReasoningEffort.Medium => "medium",
        ReasoningEffort.High => "high",
        ReasoningEffort.ExtraHigh => "xhigh",
        _ => null
    };
}