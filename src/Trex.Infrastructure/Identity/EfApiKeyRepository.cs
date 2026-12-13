using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Identity;

public sealed class AgentCredentialRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public string CapabilitiesJson { get; set; } = "[]";
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset LastUsedAtUtc { get; set; }

    public static AgentCredentialRecord FromDomain(ApiKeyCredential credential) => new()
    {
        TenantId = credential.TenantId,
        Id = credential.Id,
        Name = credential.Name,
        KeyHash = credential.KeyHash,
        CapabilitiesJson = Serialize(credential.Capabilities),
        ExpiresAtUtc = credential.ExpiresAtUtc,
        RevokedAtUtc = credential.RevokedAtUtc,
        CreatedBy = credential.CreatedBy,
        CreatedAtUtc = credential.CreatedAtUtc,
        LastUsedAtUtc = credential.LastUsedAtUtc
    };

    public ApiKeyCredential ToDomain() =>
        ApiKeyCredential.Rehydrate(
            Id,
            TenantId,
            Name,
            KeyHash,
            Deserialize(CapabilitiesJson),
            ExpiresAtUtc,
            RevokedAtUtc,
            CreatedBy,
            CreatedAtUtc,
            LastUsedAtUtc);

    private static string Serialize(IReadOnlySet<Capability> capabilities) =>
        JsonSerializer.Serialize(capabilities.Select(capability => capability.ToString()).ToArray());

    private static HashSet<Capability> Deserialize(string json) =>
        (JsonSerializer.Deserialize<string[]>(json) ?? [])
            .Select(value => Enum.TryParse<Capability>(value, ignoreCase: true, out var parsed)
                ? parsed
                : (Capability?)null)
            .Where(value => value is not null)
            .Select(value => value!.Value)
            .ToHashSet();
}

public sealed class EfApiKeyRepository(TrexDbContext dbContext) : IApiKeyRepository
{
    public async Task<ApiKeyCredential?> FindByHashAsync(
        string keyHash,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.AgentCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.KeyHash == keyHash, cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<ApiKeyCredential?> FindByIdAsync(
        string tenantId,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.AgentCredentials
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == id,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<ApiKeyCredential>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.AgentCredentials
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToList();
    }

    public async Task AddAsync(
        ApiKeyCredential credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credential);
        dbContext.AgentCredentials.Add(AgentCredentialRecord.FromDomain(credential));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        ApiKeyCredential credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var record = await dbContext.AgentCredentials
            .FirstOrDefaultAsync(
                item => item.TenantId == credential.TenantId && item.Id == credential.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Agent credential no longer exists.");

        record.KeyHash = credential.KeyHash;
        record.CapabilitiesJson = JsonSerializer.Serialize(
            credential.Capabilities.Select(capability => capability.ToString()).ToArray());
        record.ExpiresAtUtc = credential.ExpiresAtUtc;
        record.RevokedAtUtc = credential.RevokedAtUtc;
        record.LastUsedAtUtc = credential.LastUsedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}