using Microsoft.EntityFrameworkCore;

using Trex.Application.Findings;
using Trex.Domain.Findings;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Findings;

public sealed class FindingConcurrencyException(string message) : Exception(message);

public sealed class EfFindingRepository(TrexDbContext dbContext) : IFindingRepository
{
    public async Task AddAsync(Finding finding, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(finding);

        dbContext.Findings.Add(FindingRecord.FromDomain(finding));
        foreach (var evidence in finding.Evidence)
        {
            dbContext.FindingEvidence.Add(
                FindingEvidenceRecord.FromDomain(finding.TenantId, finding.Id, evidence));
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Finding?> FindAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Findings
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == findingId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        var evidence = await LoadEvidenceAsync(tenantId, findingId, cancellationToken)
            .ConfigureAwait(false);
        return record.ToDomain(evidence);
    }

    public async Task SaveAsync(
        Finding finding,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(finding);

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var record = await dbContext.Findings
            .FirstOrDefaultAsync(
                item => item.TenantId == finding.TenantId && item.Id == finding.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new FindingConcurrencyException("Finding no longer exists.");
        if (record.Revision != expectedRevision)
        {
            throw new FindingConcurrencyException("Finding was modified concurrently.");
        }

        record.Status = finding.Status;
        record.CvssV4Vector = finding.CvssV4Vector;
        record.CvssScore = finding.CvssScore;
        record.SeveritySource = finding.SeveritySource;
        record.SeverityReviewedBy = finding.SeverityReviewedBy;
        record.UpdatedAtUtc = finding.UpdatedAtUtc;
        record.VerifiedBy = finding.VerifiedBy;
        record.VerifiedAtUtc = finding.VerifiedAtUtc;
        record.Revision = finding.Revision;

        var existing = await dbContext.FindingEvidence
            .Where(item => item.TenantId == finding.TenantId && item.FindingId == finding.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        dbContext.FindingEvidence.RemoveRange(existing);
        foreach (var evidence in finding.Evidence)
        {
            dbContext.FindingEvidence.Add(
                FindingEvidenceRecord.FromDomain(finding.TenantId, finding.Id, evidence));
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new FindingConcurrencyException(
                $"Finding '{finding.Id}' was modified concurrently.");
        }
    }

    public async Task AddTransitionAsync(
        FindingTransition transition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transition);
        dbContext.FindingTransitions.Add(FindingTransitionRecord.FromDomain(transition));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Finding>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.Findings
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .OrderBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = new List<Finding>(records.Count);
        foreach (var record in records)
        {
            var evidence = await LoadEvidenceAsync(tenantId, record.Id, cancellationToken)
                .ConfigureAwait(false);
            result.Add(record.ToDomain(evidence));
        }

        return result;
    }

    public async Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.FindingTransitions
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.FindingId == findingId)
            .OrderBy(item => item.OccurredAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddRetestAsync(
        FindingRetest retest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retest);
        dbContext.FindingRetests.Add(FindingRetestRecord.FromDomain(retest));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.FindingRetests
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.FindingId == findingId)
            .OrderBy(item => item.RetestedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    private async Task<IReadOnlyList<FindingEvidenceReference>> LoadEvidenceAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken)
    {
        var records = await dbContext.FindingEvidence
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.FindingId == findingId)
            .OrderBy(item => item.Direction)
            .ThenBy(item => item.EvidenceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }
}