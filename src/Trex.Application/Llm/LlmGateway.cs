using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;

namespace Trex.Application.Llm;

/// <summary>
/// Provider-neutral gateway. A profile defines an ordered provider chain; deterministic
/// per-intent rotation selects the initial provider, and a successful selection is sticky per
/// intent. Failover is observable and never re-runs a tool call because this layer only
/// produces proposals.
/// </summary>
public sealed class LlmGateway
{
    private readonly IChatClientProvider _clients;
    private readonly ILlmProviderSelectionStore _selectionStore;
    private readonly LlmGatewayOptions _options;

    public LlmGateway(
        IChatClientProvider clients,
        ILlmProviderSelectionStore selectionStore,
        LlmGatewayOptions options)
    {
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _selectionStore = selectionStore ?? throw new ArgumentNullException(nameof(selectionStore));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<LlmResponse> GetResponseAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (profile, candidates) = await BuildCandidatesAsync(request, cancellationToken).ConfigureAwait(false);
        var failures = new List<LlmProviderFailure>();

        foreach (var provider in candidates)
        {
            var client = _clients.GetClient(provider);
            try
            {
                var response = await client
                    .GetResponseAsync(ToChatMessages(request.Messages), BuildOptions(request), cancellationToken)
                    .ConfigureAwait(false);

                var mapped = MapResponse(provider, response, failures);
                await RememberAsync(request, provider, cancellationToken).ConfigureAwait(false);
                return mapped;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                failures.Add(new LlmProviderFailure(provider, Describe(exception)));
            }
        }

        throw new LlmProviderChainException(profile.Name, failures);
    }

    public async IAsyncEnumerable<LlmStreamUpdate> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (profile, candidates) = await BuildCandidatesAsync(request, cancellationToken).ConfigureAwait(false);
        var failures = new List<LlmProviderFailure>();

        foreach (var provider in candidates)
        {
            var client = _clients.GetClient(provider);
            var emitted = false;

            await using var enumerator = client
                .GetStreamingResponseAsync(ToChatMessages(request.Messages), BuildOptions(request), cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            while (true)
            {
                LlmProviderFailure? failure = null;
                ChatResponseUpdate? update = null;

                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }

                    update = enumerator.Current;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failure = new LlmProviderFailure(provider, Describe(exception));
                }

                if (failure is not null)
                {
                    failures.Add(failure);
                    if (emitted)
                    {
                        throw new LlmProviderChainException(profile.Name, failures);
                    }

                    break;
                }

                if (update is null)
                {
                    continue;
                }

                var usage = update.Contents.OfType<UsageContent>().LastOrDefault()?.Details;
                var toolCalls = MapToolCalls(update.Contents);
                if (!string.IsNullOrEmpty(update.Text) || toolCalls.Length > 0)
                {
                    emitted = true;
                }

                yield return new LlmStreamUpdate(
                    update.Text ?? string.Empty,
                    provider,
                    update.ModelId,
                    usage is null ? null : MapUsage(usage, isEstimated: false),
                    toolCalls,
                    update.FinishReason?.ToString());
            }

            if (emitted)
            {
                await RememberAsync(request, provider, cancellationToken).ConfigureAwait(false);
                yield break;
            }
        }

        throw new LlmProviderChainException(profile.Name, failures);
    }

    private async Task<(LlmProfile Profile, IReadOnlyList<string> Candidates)> BuildCandidatesAsync(
        LlmRequest request,
        CancellationToken cancellationToken)
    {
        var profileName = request.Profile ?? _options.DefaultProfile;
        if (!_options.Profiles.TryGetValue(profileName, out var profile))
        {
            throw new InvalidOperationException($"LLM profile '{profileName}' is not configured.");
        }

        var available = profile.ProviderOrder
            .Where(name => _clients.ProviderNames.Contains(name, StringComparer.Ordinal))
            .ToArray();

        if (available.Length == 0)
        {
            throw new LlmProviderChainException(
                profile.Name,
                [new LlmProviderFailure("<none>", "No configured provider is available for this profile.")]);
        }

        var start = 0;
        if (!string.IsNullOrWhiteSpace(request.IntentId))
        {
            var selected = await _selectionStore
                .FindAsync(request.TenantId, request.EngagementId, request.IntentId, cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(selected))
            {
                var index = Array.FindIndex(available, name =>
                    string.Equals(name, selected, StringComparison.Ordinal));
                if (index >= 0)
                {
                    start = index;
                }
            }
            else if (profile.Rotation == LlmRotationMode.DeterministicPerIntent)
            {
                start = StableIndex(request, available.Length);
            }
        }

        var candidates = available.Skip(start).Concat(available.Take(start)).ToArray();
        return (profile, candidates);
    }

    private static ChatOptions BuildOptions(LlmRequest request)
    {
        var options = new ChatOptions
        {
            ModelId = request.ModelId,
            Temperature = request.Temperature is null ? null : (float)request.Temperature.Value,
            MaxOutputTokens = request.MaxOutputTokens
        };

        if (request.ResponseSchema is { } schema)
        {
            options.ResponseFormat = ChatResponseFormat.ForJsonSchema(
                schema,
                request.SchemaName ?? "trex_response",
                request.SchemaDescription);
        }

        if (request.Tools.Count > 0)
        {
            options.Tools = request.Tools
                .Select(tool => (AITool)AIFunctionFactory.CreateDeclaration(
                    tool.Name,
                    tool.Description,
                    tool.ParametersSchema,
                    null))
                .ToList();
        }

        return options;
    }

    private static LlmResponse MapResponse(
        string provider,
        ChatResponse response,
        IReadOnlyList<LlmProviderFailure> failures)
    {
        var toolCalls = response.Messages
            .SelectMany(message => MapToolCalls(message.Contents))
            .ToArray();

        return new LlmResponse(
            response.Text ?? string.Empty,
            provider,
            response.ModelId,
            response.Usage is null
                ? new LlmUsage(null, null, null, IsEstimated: true)
                : MapUsage(response.Usage, isEstimated: false),
            toolCalls,
            response.FinishReason?.ToString(),
            failures.ToArray());
    }

    private static LlmToolCall[] MapToolCalls(IEnumerable<AIContent> contents) =>
        contents
            .OfType<FunctionCallContent>()
            .Select(call => new LlmToolCall(
                call.CallId,
                call.Name,
                call.Arguments is null
                    ? JsonSerializer.SerializeToElement(new Dictionary<string, object?>())
                    : JsonSerializer.SerializeToElement(call.Arguments)))
            .ToArray();

    private static ChatMessage[] ToChatMessages(IReadOnlyList<LlmMessage> messages) =>
        messages.Select(message => new ChatMessage(message.Role, message.Content)).ToArray();

    private static LlmUsage MapUsage(UsageDetails usage, bool isEstimated) => new(
        usage.InputTokenCount,
        usage.OutputTokenCount,
        usage.TotalTokenCount,
        isEstimated);

    private async Task RememberAsync(
        LlmRequest request,
        string provider,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.IntentId))
        {
            await _selectionStore
                .SetAsync(
                    request.TenantId,
                    request.EngagementId,
                    request.IntentId,
                    provider,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static int StableIndex(LlmRequest request, int count)
    {
        var key = $"{request.TenantId}\n{request.EngagementId:D}\n{request.IntentId}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var value = (uint)((hash[0] << 24) | (hash[1] << 16) | (hash[2] << 8) | hash[3]);
        return (int)(value % (uint)count);
    }

    private static string Describe(Exception exception)
    {
        var message = exception.Message.Length > 500
            ? exception.Message[..500]
            : exception.Message;
        return $"{exception.GetType().Name}: {message}";
    }
}