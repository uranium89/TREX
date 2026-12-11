using Microsoft.EntityFrameworkCore;

using Trex.Application.Evidence;
using Trex.Domain.Evidence;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Evidence;

public sealed class EfEvidenceRepository(TrexDbContext dbContext) : IEvidenceRepository
{
    public async Task AddAsync(EvidenceRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var existing = await dbContext.EvidenceRecords
            .AsNoTracking()
            .AnyAsync(
                item => item.TenantId == record.TenantId && item.Id == record.Id,
                cancellationToken)
            .ConfigureAwait(false);
        if (existing)
        {
            throw new InvalidOperationException("An evidence record with the same id already exists.");
        }

        dbContext.EvidenceRecords.Add(EvidenceRecordRecord.FromDomain(record));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EvidenceRecord?> FindAsync(
        string tenantId,
        Guid evidenceId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EvidenceRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == evidenceId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<EvidenceRecord>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.EvidenceRecords
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .OrderBy(item => item.CapturedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }
}

public sealed class EfEvidenceBlobStore(TrexDbContext dbContext) : IEvidenceBlobStore
{
    public async Task AddAsync(
        string tenantId,
        EvidenceBlob blob,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(blob);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO evidence_blobs
                (tenant_id, sha256, ciphertext, key_id, plaintext_length, created_at_utc)
            VALUES
                ({tenantId}, {blob.Sha256}, {blob.Ciphertext}, {blob.KeyId},
                 {blob.PlaintextLength}, {blob.CreatedAtUtc})
            ON CONFLICT (tenant_id, sha256) DO NOTHING
            """,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<EvidenceBlob?> FindAsync(
        string tenantId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EvidenceBlobs
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Sha256 == sha256,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }
}