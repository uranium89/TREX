using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// HTTP adapter for the <c>pi-bridge</c> sidecar. Responses are mapped into bounded,
/// credential-free application records; bridge bodies, tokens, and stack traces are never
/// logged or surfaced to callers.
/// </summary>
public sealed class PiBridgeHttpClient : IPiBridgeAdminClient, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PiBridgeOptions _options;
    private readonly HttpClient _http;

    public PiBridgeHttpClient(PiBridgeOptions options, HttpMessageHandler? handler = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var baseAddress)
            ? baseAddress
            : null;
        _http.Timeout = TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds));
    }

    public async Task<PiBridgeStatusView> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return new PiBridgeStatusView(
                Configured: false,
                Reachable: false,
                PiVersion: null,
                AuthenticatedProviders: [],
                AvailableModels: [],
                Diagnostic: "Pi bridge is disabled.");
        }

        try
        {
            using var healthResponse = await _http
                .GetAsync("health", cancellationToken)
                .ConfigureAwait(false);
            if (!healthResponse.IsSuccessStatusCode)
            {
                return Unreachable();
            }

            var health = await healthResponse.Content
                .ReadFromJsonAsync<HealthPayload>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);

            using var modelsRequest = new HttpRequestMessage(HttpMethod.Get, "v1/models");
            ApplyAuthorization(modelsRequest);
            using var modelsResponse = await _http
                .SendAsync(modelsRequest, cancellationToken)
                .ConfigureAwait(false);
            if (!modelsResponse.IsSuccessStatusCode)
            {
                return Unreachable(health?.PiVersion);
            }

            var models = await modelsResponse.Content
                .ReadFromJsonAsync<ModelsPayload>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);

            return new PiBridgeStatusView(
                Configured: true,
                Reachable: true,
                PiVersion: health?.PiVersion,
                AuthenticatedProviders: health?.AuthenticatedProviders ?? [],
                AvailableModels: (models?.Models ?? [])
                    .Select(model => new PiBridgeModelItem(
                        model.Provider ?? "unknown",
                        model.ModelId ?? "unknown",
                        model.DisplayName ?? model.ModelId ?? "unknown",
                        model.Authenticated))
                    .ToArray(),
                Diagnostic: null);
        }
        catch (HttpRequestException)
        {
            return Unreachable();
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unreachable();
        }
    }

    public async Task<PiBridgeCompletionResult> CompleteAsync(
        PiBridgeCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureEnabled();

        using var message = new HttpRequestMessage(HttpMethod.Post, "v1/completions")
        {
            Content = JsonContent.Create(request, options: JsonOptions)
        };
        ApplyAuthorization(message);
        using var response = await _http
            .SendAsync(message, cancellationToken)
            .ConfigureAwait(false);
        EnsureSuccess(response);

        var payload = await response.Content
            .ReadFromJsonAsync<CompletionPayload>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (payload is null)
        {
            throw new InvalidOperationException("Pi bridge returned an empty completion.");
        }

        return new PiBridgeCompletionResult(
            payload.Text ?? string.Empty,
            ToUsage(payload.Usage),
            payload.Status ?? "Completed");
    }

    public async Task<PiBridgeAgentRunResult> RunAgentAsync(
        PiBridgeAgentRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureEnabled();

        using var message = new HttpRequestMessage(HttpMethod.Post, "v1/agent-runs")
        {
            Content = JsonContent.Create(request, options: JsonOptions)
        };
        ApplyAuthorization(message);
        using var response = await _http
            .SendAsync(message, cancellationToken)
            .ConfigureAwait(false);
        EnsureSuccess(response);

        var payload = await response.Content
            .ReadFromJsonAsync<AgentRunPayload>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (payload is null)
        {
            throw new InvalidOperationException("Pi bridge returned an empty agent run result.");
        }

        return new PiBridgeAgentRunResult(
            payload.Status ?? "Failed",
            payload.SummaryText ?? string.Empty,
            payload.ToolCallsExecuted,
            ToUsage(payload.Usage),
            payload.Trace ?? []);
    }

    public async Task AbortAgentRunAsync(
        string runId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        EnsureEnabled();

        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            $"v1/agent-runs/{Uri.EscapeDataString(runId)}/abort");
        ApplyAuthorization(message);
        using var response = await _http
            .SendAsync(message, cancellationToken)
            .ConfigureAwait(false);
        EnsureSuccess(response);
    }

    public void Dispose() => _http.Dispose();

    private void EnsureEnabled()
    {
        if (!_options.Enabled)
        {
            throw new InvalidOperationException("Pi bridge is disabled.");
        }
    }

    private void ApplyAuthorization(HttpRequestMessage message)
    {
        if (!string.IsNullOrWhiteSpace(_options.AuthToken))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.AuthToken);
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            // Status only: the bridge body may contain operational detail we do not surface.
            throw new HttpRequestException(
                $"Pi bridge request failed with HTTP {(int)response.StatusCode}.");
        }
    }

    private static PiBridgeStatusView Unreachable(string? piVersion = null) => new(
        Configured: true,
        Reachable: false,
        PiVersion: piVersion,
        AuthenticatedProviders: [],
        AvailableModels: [],
        Diagnostic: "Pi bridge is unreachable.");

    private static PiBridgeTokenUsage ToUsage(UsagePayload? usage) => new(
        usage?.InputTokens ?? 0,
        usage?.OutputTokens ?? 0,
        usage?.TotalTokens ?? (usage?.InputTokens ?? 0) + (usage?.OutputTokens ?? 0));

    private sealed record HealthPayload(
        bool Ok,
        bool PiAvailable,
        string? PiVersion,
        bool AuthFilePresent,
        IReadOnlyList<string>? AuthenticatedProviders);

    private sealed record ModelsPayload(IReadOnlyList<ModelPayload>? Models);

    private sealed record ModelPayload(
        string? Provider,
        string? ModelId,
        string? DisplayName,
        bool Authenticated);

    private sealed record UsagePayload(long InputTokens, long OutputTokens, long TotalTokens);

    private sealed record CompletionPayload(string? Text, UsagePayload? Usage, string? Status);

    private sealed record AgentRunPayload(
        string? Status,
        string? SummaryText,
        int ToolCallsExecuted,
        UsagePayload? Usage,
        IReadOnlyList<string>? Trace);
}