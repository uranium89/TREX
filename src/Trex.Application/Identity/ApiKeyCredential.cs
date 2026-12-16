using Trex.Application.Engagements;
using Trex.Domain.Audit;

namespace Trex.Application.Identity;

/// <summary>
/// A tenant-scoped machine credential that lets an external agent authenticate without an
/// interactive login. The plaintext key is generated server-side and stored only as a SHA-256
/// hash; the credential maps to a fixed capability subset.
/// </summary>
public sealed record ApiKeyCredential
{
    private ApiKeyCredential(
        Guid id,
        string tenantId,
        string name,
        string keyHash,
        IReadOnlySet<Capability> capabilities,
        DateTimeOffset? expiresAtUtc,
        DateTimeOffset? revokedAtUtc,
        string createdBy,
        DateTimeOffset createdAtUtc,
        DateTimeOffset lastUsedAtUtc)
    {
        Id = id;
        TenantId = tenantId;
        Name = name;
        KeyHash = keyHash;
        Capabilities = capabilities;
        ExpiresAtUtc = expiresAtUtc;
        RevokedAtUtc = revokedAtUtc;
        CreatedBy = createdBy;
        CreatedAtUtc = createdAtUtc;
        LastUsedAtUtc = lastUsedAtUtc;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public string Name { get; }

    public string KeyHash { get; }

    public IReadOnlySet<Capability> Capabilities { get; }

    public DateTimeOffset? ExpiresAtUtc { get; }

    public DateTimeOffset? RevokedAtUtc { get; }

    public string CreatedBy { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset LastUsedAtUtc { get; }

    public bool IsActiveAt(DateTimeOffset instant) =>
        RevokedAtUtc is null
        && (ExpiresAtUtc is null || instant.ToUniversalTime() < ExpiresAtUtc.Value.ToUniversalTime());

    public static ApiKeyCredential Create(
        string tenantId,
        string name,
        string keyHash,
        IReadOnlySet<Capability> capabilities,
        DateTimeOffset? expiresAtUtc,
        string createdBy,
        DateTimeOffset createdAtUtc,
        Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy, nameof(createdBy));
        if (name.Trim().Length > 200)
        {
            throw new ArgumentException("Agent key name is too long.", nameof(name));
        }

        if (string.IsNullOrWhiteSpace(keyHash) || keyHash.Length != 64)
        {
            throw new ArgumentException("Agent key hash must be 64 hex characters.", nameof(keyHash));
        }

        var distinct = EnsureCapabilities(capabilities);
        var created = createdAtUtc.ToUniversalTime();
        if (expiresAtUtc is { } expiry && expiry.ToUniversalTime() <= created)
        {
            throw new ArgumentException("Agent key expiry must be after creation.", nameof(expiresAtUtc));
        }

        return new ApiKeyCredential(
            id ?? Guid.NewGuid(),
            tenantId.Trim(),
            name.Trim(),
            keyHash,
            distinct,
            expiresAtUtc?.ToUniversalTime(),
            null,
            createdBy.Trim(),
            created,
            created);
    }

    public static ApiKeyCredential Rehydrate(
        Guid id,
        string tenantId,
        string name,
        string keyHash,
        IReadOnlySet<Capability> capabilities,
        DateTimeOffset? expiresAtUtc,
        DateTimeOffset? revokedAtUtc,
        string createdBy,
        DateTimeOffset createdAtUtc,
        DateTimeOffset lastUsedAtUtc) =>
        new(
            id,
            tenantId,
            name,
            keyHash,
            EnsureCapabilities(capabilities),
            expiresAtUtc?.ToUniversalTime(),
            revokedAtUtc?.ToUniversalTime(),
            createdBy,
            createdAtUtc.ToUniversalTime(),
            lastUsedAtUtc.ToUniversalTime());

    public ApiKeyCredential Revoke(DateTimeOffset revokedAtUtc) =>
        new(
            Id,
            TenantId,
            Name,
            KeyHash,
            Capabilities,
            ExpiresAtUtc,
            revokedAtUtc.ToUniversalTime(),
            CreatedBy,
            CreatedAtUtc,
            LastUsedAtUtc);

    public ApiKeyCredential Rotate(string newKeyHash, DateTimeOffset rotatedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(newKeyHash) || newKeyHash.Length != 64)
        {
            throw new ArgumentException("Agent key hash must be 64 hex characters.", nameof(newKeyHash));
        }

        if (RevokedAtUtc is not null)
        {
            throw new AgentKeyStateException(
                "A revoked agent key cannot be rotated; create a new key instead.");
        }

        return new(
            Id,
            TenantId,
            Name,
            newKeyHash,
            Capabilities,
            ExpiresAtUtc,
            null,
            CreatedBy,
            CreatedAtUtc,
            rotatedAtUtc.ToUniversalTime());
    }

    public ApiKeyCredential Touch(DateTimeOffset seenAtUtc) =>
        new(
            Id,
            TenantId,
            Name,
            KeyHash,
            Capabilities,
            ExpiresAtUtc,
            RevokedAtUtc,
            CreatedBy,
            CreatedAtUtc,
            seenAtUtc.ToUniversalTime());

    private static HashSet<Capability> EnsureCapabilities(IReadOnlySet<Capability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        var known = Enum.GetValues<Capability>().ToHashSet();
        if (capabilities.Count == 0 || capabilities.Any(capability => !known.Contains(capability)))
        {
            throw new ArgumentException(
                "Agent key capabilities must be a non-empty set of known capabilities.",
                nameof(capabilities));
        }

        return capabilities.ToHashSet();
    }

    public ActorContext ToActor() => new(Id.ToString("D"), AuditActorCategory.ServiceAccount);
}