using Microsoft.EntityFrameworkCore;

using Trex.Application.Security;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Security;

public sealed class SecretRecord
{
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string EnvelopeJson { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public SecretEntry ToDomain() => new(TenantId, Name, EnvelopeJson, UpdatedAtUtc);

    public static SecretRecord FromDomain(SecretEntry entry) => new()
    {
        TenantId = entry.TenantId,
        Name = entry.Name,
        EnvelopeJson = entry.EnvelopeJson,
        UpdatedAtUtc = entry.UpdatedAtUtc
    };
}

public sealed class EfSecretRepository(TrexDbContext dbContext) : ISecretRepository
{
    public async Task<SecretEntry?> FindAsync(
        string tenantId,
        string name,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Secrets
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Name == name,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<SecretEntry>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.Secrets
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(SecretEntry entry, CancellationToken cancellationToken = default)
    {
        dbContext.Secrets.Add(SecretRecord.FromDomain(entry));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(SecretEntry entry, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Secrets
            .FirstOrDefaultAsync(
                item => item.TenantId == entry.TenantId && item.Name == entry.Name,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Secret no longer exists.");
        record.EnvelopeJson = entry.EnvelopeJson;
        record.UpdatedAtUtc = entry.UpdatedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(
        string tenantId,
        string name,
        CancellationToken cancellationToken = default)
    {
        await dbContext.Secrets
            .Where(item => item.TenantId == tenantId && item.Name == name)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}