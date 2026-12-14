using Microsoft.Extensions.AI;

namespace Trex.Application.Llm;

/// <summary>
/// One database-backed LLM profile resolved for a request. <see cref="ApiKey"/> is populated
/// only for non-Pi providers and must never be logged or returned to callers.
/// </summary>
public sealed record ResolvedLlmProfile(
    Guid? ProfileId,
    string Name,
    string ProviderKind,
    string ModelId,
    string? BaseUrl,
    string? ApiKey,
    string ThinkingMode,
    int RequestsPerMinute,
    int RequestsPerSecond,
    bool IsPiHarness);

/// <summary>
/// Resolves tenant/engagement-bound profiles from persistent storage. Implementations must
/// enforce tenant isolation, prefer engagement bindings, and skip circuit-tripped profiles.
/// </summary>
public interface ILlmProfileResolver
{
    Task<IReadOnlyList<ResolvedLlmProfile>> ResolveForEngagementAsync(
        string tenantId,
        Guid? engagementId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Creates the provider client for a resolved database profile. Lives in the application layer
/// so <see cref="LlmGateway"/> never references infrastructure adapters.
/// </summary>
public interface ILlmProfileClientFactory
{
    IChatClient Create(ResolvedLlmProfile profile);
}