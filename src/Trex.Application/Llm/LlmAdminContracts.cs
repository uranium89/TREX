namespace Trex.Application.Llm;

public sealed record LlmProfileView(
    Guid Id,
    string Name,
    string ProviderKind,
    string ModelId,
    string? BaseUrl,
    string KeySuffix,
    int RequestsPerMinute,
    int RequestsPerSecond,
    int Priority,
    string ThinkingMode,
    bool IsActiveDefault,
    bool CircuitOpen,
    DateTimeOffset? CircuitTrippedUntilUtc,
    int FailureCount);

public sealed record CreateLlmProfileRequest(
    string Name,
    string ProviderKind,
    string ModelId,
    string? BaseUrl,
    string? ApiKey,
    int RequestsPerMinute,
    int RequestsPerSecond,
    int Priority,
    string ThinkingMode);

public sealed record LlmRetryPolicyView(
    int MaxRetries,
    int BaseDelayMs,
    int MaxDelayMs,
    int CircuitBreakSeconds,
    bool PoolFailoverEnabled);

public sealed record EngagementLlmView(
    Guid EngagementId,
    IReadOnlyList<Guid> ProfileIds,
    bool RotateWorkers);

public interface ILlmAdminService
{
    Task<IReadOnlyList<LlmProfileView>> ListProfilesAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<LlmProfileView> CreateProfileAsync(
        string tenantId,
        CreateLlmProfileRequest request,
        CancellationToken cancellationToken = default);

    Task<LlmProfileView?> UpdateProfileAsync(
        string tenantId,
        Guid profileId,
        CreateLlmProfileRequest request,
        CancellationToken cancellationToken = default);

    Task<LlmProfileView?> ActivateProfileAsync(
        string tenantId,
        Guid profileId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteProfileAsync(
        string tenantId,
        Guid profileId,
        CancellationToken cancellationToken = default);

    Task<LlmRetryPolicyView> GetRetryPolicyAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<LlmRetryPolicyView> SetRetryPolicyAsync(
        string tenantId,
        LlmRetryPolicyView policy,
        CancellationToken cancellationToken = default);

    Task<EngagementLlmView?> GetEngagementLlmAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<EngagementLlmView> SetEngagementLlmAsync(
        string tenantId,
        Guid engagementId,
        EngagementLlmView view,
        CancellationToken cancellationToken = default);
}

public static class LlmWorkerRotation
{
    public static IReadOnlyList<Guid> Order(
        IReadOnlyList<Guid> profileIds,
        string intentId,
        bool rotateWorkers)
    {
        if (profileIds.Count <= 1 || !rotateWorkers)
        {
            return profileIds;
        }

        var offset = (int)((uint)StringComparer.Ordinal.GetHashCode(intentId) % profileIds.Count);
        return profileIds.Skip(offset).Concat(profileIds.Take(offset)).ToArray();
    }
}