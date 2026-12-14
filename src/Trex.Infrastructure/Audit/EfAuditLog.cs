using Microsoft.EntityFrameworkCore;

using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Audit;

/// <summary>
/// PostgreSQL-backed append-only audit store. Appends are serialized per tenant with a
/// transaction-scoped advisory lock so concurrent writers cannot fork the hash chain.
/// </summary>
public sealed class EfAuditLog(TrexDbContext dbContext) : IAuditLog
{
    public async Task<AuditEntry> AppendAsync(
        AuditEntryDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;

        await dbContext.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtext({0}))",
            [draft.TenantId],
            cancellationToken).ConfigureAwait(false);

        var previous = await EntriesFor(draft.TenantId)
            .OrderByDescending(entry => entry.Sequence)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var sequence = previous is null ? 1 : previous.Sequence + 1;
        var previousHash = previous?.EntryHash ?? AuditHashChain.GenesisHash;

        var entry = AuditEntry.Create(
            draft.TenantId,
            sequence,
            draft.EngagementId,
            draft.ActorId,
            draft.ActorCategory,
            draft.Action,
            draft.OccurredAtUtc,
            draft.CorrelationId,
            draft.Outcome,
            draft.Reason,
            previousHash);

        dbContext.AuditEntries.Add(AuditEntryRecord.FromDomain(entry));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return entry;
    }

    public async Task<IReadOnlyList<AuditEntry>> ReadAsync(
        string tenantId,
        string? engagementId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        var query = EntriesFor(tenantId);

        if (!string.IsNullOrWhiteSpace(engagementId))
        {
            query = query.Where(entry => entry.EngagementId == engagementId);
        }

        var records = await query
            .OrderBy(entry => entry.Sequence)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<AuditVerificationResult> VerifyAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        var records = await EntriesFor(tenantId)
            .OrderBy(entry => entry.Sequence)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return AuditHashChain.Verify(records.Select(record => record.ToDomain()).ToArray());
    }

    /// <summary>
    /// Global kill-switch audit events use the reserved global tenant id. They must remain
    /// readable while a tenant query filter is active, otherwise the next global event can
    /// reuse sequence 1 and violate the audit primary key.
    /// </summary>
    private IQueryable<AuditEntryRecord> EntriesFor(string tenantId)
    {
        var query = dbContext.AuditEntries.AsNoTracking();
        if (string.Equals(tenantId, StopState.GlobalTenantId, StringComparison.Ordinal))
        {
            query = query.IgnoreQueryFilters();
        }

        return query.Where(entry => entry.TenantId == tenantId);
    }
}