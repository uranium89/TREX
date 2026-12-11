using Microsoft.EntityFrameworkCore;

using Trex.Application.Archive;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Archive;

public sealed class EngagementArchiveRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public ArchiveStatus Status { get; set; }
    public string StoragePath { get; set; } = string.Empty;
    public string CiphertextSha256 { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public DateTimeOffset? RestoredAtUtc { get; set; }
    public Guid? RestoredEngagementId { get; set; }
    public string? FailureReason { get; set; }

    public static EngagementArchiveRecord FromDomain(EngagementArchive archive) => new()
    {
        Id = archive.Id,
        TenantId = archive.TenantId,
        EngagementId = archive.EngagementId,
        Status = archive.Status,
        StoragePath = archive.StoragePath,
        CiphertextSha256 = archive.CiphertextSha256,
        CreatedAtUtc = archive.CreatedAtUtc,
        VerifiedAtUtc = archive.VerifiedAtUtc,
        RestoredAtUtc = archive.RestoredAtUtc,
        RestoredEngagementId = archive.RestoredEngagementId,
        FailureReason = archive.FailureReason
    };

    public EngagementArchive ToDomain() => new(
        Id, TenantId, EngagementId, Status, StoragePath, CiphertextSha256,
        CreatedAtUtc, VerifiedAtUtc, RestoredAtUtc, RestoredEngagementId, FailureReason);
}

public sealed class EfArchiveRecordRepository(TrexDbContext dbContext) : IArchiveRecordRepository
{
    public async Task AddAsync(
        EngagementArchive archive, CancellationToken cancellationToken = default)
    {
        dbContext.EngagementArchives.Add(EngagementArchiveRecord.FromDomain(archive));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EngagementArchive?> FindAsync(
        string tenantId, Guid archiveId, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EngagementArchives
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == archiveId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<EngagementArchive>> ListAsync(
        string tenantId, CancellationToken cancellationToken = default)
    {
        var records = await dbContext.EngagementArchives
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderBy(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task SaveAsync(
        EngagementArchive archive, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EngagementArchives
            .FirstOrDefaultAsync(
                item => item.TenantId == archive.TenantId && item.Id == archive.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Archive record no longer exists.");
        record.Status = archive.Status;
        record.RestoredAtUtc = archive.RestoredAtUtc;
        record.RestoredEngagementId = archive.RestoredEngagementId;
        record.FailureReason = archive.FailureReason;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}