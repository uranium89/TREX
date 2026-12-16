namespace Trex.Application.Identity;

public interface IApiKeyRepository
{
    Task<ApiKeyCredential?> FindByHashAsync(string keyHash, CancellationToken cancellationToken = default);

    Task<ApiKeyCredential?> FindByIdAsync(
        string tenantId,
        Guid id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApiKeyCredential>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(ApiKeyCredential credential, CancellationToken cancellationToken = default);

    Task SaveAsync(ApiKeyCredential credential, CancellationToken cancellationToken = default);
}

/// <summary>Returned once at creation/rotation; the plaintext key must never be persisted or re-returned.</summary>
public sealed record ApiKeyCreated(
    Guid Id,
    string Name,
    IReadOnlyList<string> Capabilities,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    string PlaintextKey);

public sealed record ApiKeySummary(
    Guid Id,
    string Name,
    IReadOnlyList<string> Capabilities,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    DateTimeOffset LastUsedAtUtc);

public sealed record ApiKeyValidationResult(
    string TenantId,
    Guid Id,
    IReadOnlySet<Capability> Capabilities);

public sealed record CreateAgentKeyRequest(
    string Name,
    IReadOnlyList<Capability> Capabilities,
    DateTimeOffset? ExpiresAtUtc = null);

public sealed class AgentKeyAuthorizationException(string message) : Exception(message);

public sealed class AgentKeyNotFoundException(string message) : Exception(message);

public sealed class AgentKeyStateException(string message) : Exception(message);