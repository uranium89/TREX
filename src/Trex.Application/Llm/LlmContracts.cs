using System.Text.Json;

using Microsoft.Extensions.AI;

namespace Trex.Application.Llm;

/// <summary>Provider-neutral message at the LLM application boundary.</summary>
public sealed record LlmMessage(ChatRole Role, string Content);

/// <summary>Provider-neutral tool declaration. Schemas are JSON Schema objects.</summary>
public sealed record LlmToolDefinition(
    string Name,
    string Description,
    JsonElement ParametersSchema);

public sealed record LlmToolCall(
    string CallId,
    string Name,
    JsonElement Arguments);

public sealed record LlmUsage(
    long? InputTokens,
    long? OutputTokens,
    long? TotalTokens,
    bool IsEstimated)
{
    public long EffectiveTotal => TotalTokens
        ?? (InputTokens ?? 0) + (OutputTokens ?? 0);
}

public sealed record LlmRequest
{
    public required string TenantId { get; init; }

    public required Guid EngagementId { get; init; }

    public required IReadOnlyList<LlmMessage> Messages { get; init; }

    public string? IntentId { get; init; }

    public string? WorkerId { get; init; }

    public string? Profile { get; init; }

    public string? ModelId { get; init; }

    public double? Temperature { get; init; }

    public int? MaxOutputTokens { get; init; }

    public int EstimatedOutputTokens { get; init; } = 512;

    public JsonElement? ResponseSchema { get; init; }

    public string? SchemaName { get; init; }

    public string? SchemaDescription { get; init; }

    public IReadOnlyList<LlmToolDefinition> Tools { get; init; } = [];
}

public sealed record LlmProviderFailure(string Provider, string Reason);

public sealed record LlmResponse(
    string Text,
    string Provider,
    string? ModelId,
    LlmUsage Usage,
    IReadOnlyList<LlmToolCall> ToolCalls,
    string? FinishReason,
    IReadOnlyList<LlmProviderFailure> Failures);

public sealed record LlmStreamUpdate(
    string Text,
    string Provider,
    string? ModelId,
    LlmUsage? Usage,
    IReadOnlyList<LlmToolCall> ToolCalls,
    string? FinishReason);

public sealed record LlmProfile(
    string Name,
    IReadOnlyList<string> ProviderOrder,
    LlmRotationMode Rotation = LlmRotationMode.DeterministicPerIntent);

public enum LlmRotationMode
{
    Ordered,
    DeterministicPerIntent
}

public sealed record LlmGatewayOptions
{
    public required IReadOnlyDictionary<string, LlmProfile> Profiles { get; init; }

    public string DefaultProfile { get; init; } = "default";
}

public interface IChatClientProvider
{
    IReadOnlyList<string> ProviderNames { get; }

    IChatClient GetClient(string providerName);
}

public interface ILlmProviderSelectionStore
{
    Task<string?> FindAsync(
        string tenantId,
        Guid engagementId,
        string intentId,
        CancellationToken cancellationToken = default);

    Task SetAsync(
        string tenantId,
        Guid engagementId,
        string intentId,
        string provider,
        CancellationToken cancellationToken = default);
}

public sealed class LlmProviderChainException : Exception
{
    public LlmProviderChainException(string profile, IReadOnlyList<LlmProviderFailure> failures)
        : base($"All providers in LLM profile '{profile}' failed.")
    {
        Profile = profile;
        Failures = failures;
    }

    public string Profile { get; }

    public IReadOnlyList<LlmProviderFailure> Failures { get; }
}

public sealed class LlmResponseFormatException : Exception
{
    public LlmResponseFormatException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}