using Microsoft.EntityFrameworkCore;

using Trex.Application.Retention;
using Trex.Domain.Engagements;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Retention;

public sealed class RetentionPolicyRecord
{
    public string TenantId { get; set; } = string.Empty;
    public int EvidenceDays { get; set; }
    public int FindingsDays { get; set; }
    public int EngagementsDays { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
}

public sealed class LegalHoldRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public LegalHoldScope Scope { get; set; }
    public Guid? EngagementId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string PlacedBy { get; set; } = string.Empty;
    public DateTimeOffset PlacedAtUtc { get; set; }
    public string? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAtUtc { get; set; }

    public static LegalHoldRecord FromDomain(LegalHold hold) => new()
    {
        Id = hold.Id,
        TenantId = hold.TenantId,
        Scope = hold.Scope,
        EngagementId = hold.EngagementId,
        Reason = hold.Reason,
        PlacedBy = hold.PlacedBy,
        PlacedAtUtc = hold.PlacedAtUtc,
        ReleasedBy = hold.ReleasedBy,
        ReleasedAtUtc = hold.ReleasedAtUtc
    };

    public LegalHold ToDomain() => LegalHold.Rehydrate(
        Id, TenantId, Scope, EngagementId, Reason, PlacedBy, PlacedAtUtc,
        ReleasedBy, ReleasedAtUtc);
}

public sealed class EfRetentionStore(TrexDbContext dbContext) : IRetentionStore
{
    public async Task<RetentionPolicy?> FindPolicyAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.RetentionPolicies
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.TenantId == tenantId, cancellationToken)
            .ConfigureAwait(false);
        return record is null
            ? null
            : new RetentionPolicy
            {
                EvidenceDays = record.EvidenceDays,
                FindingsDays = record.FindingsDays,
                EngagementsDays = record.EngagementsDays
            };
    }

    public async Task SavePolicyAsync(
        string tenantId,
        RetentionPolicy policy,
        DateTimeOffset updatedAtUtc,
        string updatedBy,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.RetentionPolicies
            .FirstOrDefaultAsync(item => item.TenantId == tenantId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            dbContext.RetentionPolicies.Add(new RetentionPolicyRecord
            {
                TenantId = tenantId,
                EvidenceDays = policy.EvidenceDays,
                FindingsDays = policy.FindingsDays,
                EngagementsDays = policy.EngagementsDays,
                UpdatedAtUtc = updatedAtUtc,
                UpdatedBy = updatedBy
            });
        }
        else
        {
            record.EvidenceDays = policy.EvidenceDays;
            record.FindingsDays = policy.FindingsDays;
            record.EngagementsDays = policy.EngagementsDays;
            record.UpdatedAtUtc = updatedAtUtc;
            record.UpdatedBy = updatedBy;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LegalHold>> ListHoldsAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.LegalHolds
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderBy(item => item.PlacedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddHoldAsync(LegalHold hold, CancellationToken cancellationToken = default)
    {
        dbContext.LegalHolds.Add(LegalHoldRecord.FromDomain(hold));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveHoldAsync(LegalHold hold, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.LegalHolds
            .FirstOrDefaultAsync(item => item.TenantId == hold.TenantId && item.Id == hold.Id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Legal hold no longer exists.");
        record.ReleasedBy = hold.ReleasedBy;
        record.ReleasedAtUtc = hold.ReleasedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> DeleteEvidenceAsync(
        string tenantId,
        DateTimeOffset cutoff,
        IReadOnlySet<Guid> excludedEngagementIds,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.EvidenceRecords
            .Where(item => item.TenantId == tenantId && item.CapturedAtUtc < cutoff);
        if (excludedEngagementIds.Count > 0)
        {
            query = query.Where(item => !excludedEngagementIds.Contains(item.EngagementId));
        }

        return await query.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> DeleteFindingsAsync(
        string tenantId,
        DateTimeOffset cutoff,
        IReadOnlySet<Guid> excludedEngagementIds,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Findings
            .Where(item => item.TenantId == tenantId && item.CreatedAtUtc < cutoff);
        if (excludedEngagementIds.Count > 0)
        {
            query = query.Where(item => !excludedEngagementIds.Contains(item.EngagementId));
        }

        var ids = await query.Select(item => item.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (ids.Count == 0)
        {
            return 0;
        }

        await dbContext.FindingEvidence
            .Where(item => item.TenantId == tenantId && ids.Contains(item.FindingId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await dbContext.FindingRetests
            .Where(item => item.TenantId == tenantId && ids.Contains(item.FindingId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await dbContext.FindingTransitions
            .Where(item => item.TenantId == tenantId && ids.Contains(item.FindingId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return await dbContext.Findings
            .Where(item => item.TenantId == tenantId && ids.Contains(item.Id))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> DeleteEngagementsAsync(
        string tenantId,
        DateTimeOffset cutoff,
        IReadOnlySet<Guid> excludedEngagementIds,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Engagements.Where(item =>
            item.TenantId == tenantId
            && item.CreatedAtUtc < cutoff
            && (item.State == EngagementState.Completed || item.State == EngagementState.Aborted));
        if (excludedEngagementIds.Count > 0)
        {
            query = query.Where(item => !excludedEngagementIds.Contains(item.Id));
        }

        return await query.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}