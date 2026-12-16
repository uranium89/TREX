using System.Security.Cryptography;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Identity;

/// <summary>
/// Sole authority for machine API-key lifecycle. Keys are generated server-side, returned once
/// in plaintext, and stored only as a SHA-256 hash. Mutations require a Human actor and are audited.
/// </summary>
public sealed class ApiKeyService(
    IApiKeyRepository repository,
    AuditService audit,
    IClock clock)
{
    /// <summary>Throttle for the last-used write so validation does not update the row per call.</summary>
    private static readonly TimeSpan LastUsedTouchInterval = TimeSpan.FromMinutes(1);
    public async Task<ApiKeyCreated> CreateAsync(
        string tenantId,
        string name,
        IReadOnlySet<Capability> capabilities,
        DateTimeOffset? expiresAtUtc,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        EnsureHuman(actor);

        var (plaintext, hash) = GenerateKey();
        var credential = ApiKeyCredential.Create(
            tenantId, name, hash, capabilities, expiresAtUtc, actor.Id, clock.UtcNow);
        await repository.AddAsync(credential, cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId, actor, "agent_key.created",
            $"Agent key '{credential.Name}' ({credential.Id:D}) created.",
            correlationId, cancellationToken).ConfigureAwait(false);

        return ToCreated(credential, plaintext);
    }

    public async Task<ApiKeyValidationResult?> ValidateAsync(
        string plaintextKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plaintextKey) || plaintextKey.Length > 256)
        {
            return null;
        }

        var credential = await repository
            .FindByHashAsync(SessionService.Hash(plaintextKey), cancellationToken)
            .ConfigureAwait(false);
        var now = clock.UtcNow;
        if (credential is null || !credential.IsActiveAt(now))
        {
            return null;
        }

        if (now - credential.LastUsedAtUtc >= LastUsedTouchInterval)
        {
            try
            {
                await repository
                    .SaveAsync(credential.Touch(now), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // The key was revoked or deleted concurrently; it is no longer valid.
                return null;
            }
        }

        return new ApiKeyValidationResult(credential.TenantId, credential.Id, credential.Capabilities);
    }

    public async Task<ApiKeyCreated> RotateAsync(
        string tenantId,
        Guid id,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        EnsureHuman(actor);

        var credential = await repository
            .FindByIdAsync(tenantId, id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new AgentKeyNotFoundException("Agent key was not found in this tenant.");

        var (plaintext, hash) = GenerateKey();
        await repository
            .SaveAsync(credential.Rotate(hash, clock.UtcNow), cancellationToken)
            .ConfigureAwait(false);
        await AuditAsync(
            tenantId, actor, "agent_key.rotated",
            $"Agent key '{credential.Name}' ({credential.Id:D}) rotated.",
            correlationId, cancellationToken).ConfigureAwait(false);

        return ToCreated(credential, plaintext);
    }

    public async Task RevokeAsync(
        string tenantId,
        Guid id,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        EnsureHuman(actor);

        var credential = await repository
            .FindByIdAsync(tenantId, id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new AgentKeyNotFoundException("Agent key was not found in this tenant.");

        await repository
            .SaveAsync(credential.Revoke(clock.UtcNow), cancellationToken)
            .ConfigureAwait(false);
        await AuditAsync(
            tenantId, actor, "agent_key.revoked",
            $"Agent key '{credential.Name}' ({credential.Id:D}) revoked.",
            correlationId, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<ApiKeyCredential>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        repository.ListAsync(tenantId, cancellationToken);

    private static (string Plaintext, string Hash) GenerateKey()
    {
        var plaintext = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (plaintext, SessionService.Hash(plaintext));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static ApiKeyCreated ToCreated(ApiKeyCredential credential, string plaintext) => new(
        credential.Id,
        credential.Name,
        credential.Capabilities.Select(capability => capability.ToString()).Order().ToArray(),
        credential.CreatedAtUtc,
        credential.ExpiresAtUtc,
        plaintext);

    private static void EnsureHuman(ActorContext actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Category != AuditActorCategory.Human)
        {
            throw new AgentKeyAuthorizationException(
                "Only a human may create, rotate, or revoke agent keys.");
        }
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        CancellationToken cancellationToken) =>
        audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = reason
            },
            cancellationToken);
}