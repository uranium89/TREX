using Microsoft.EntityFrameworkCore;

using Trex.Application.Agent;
using Trex.Domain.Agent;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Agent;

/// <summary>
/// Atomic PostgreSQL intent claims. `FOR UPDATE SKIP LOCKED` makes concurrent workers claim
/// different pending intents without duplicate execution.
/// </summary>
public sealed class EfIntentClaimStore(TrexDbContext dbContext) : IIntentClaimStore
{
    public async Task<Intent?> ClaimAsync(
        string tenantId,
        Guid engagementId,
        Guid intentId,
        string workerId,
        DateTimeOffset claimedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        dbContext.ChangeTracker.Clear();

        var record = await dbContext.Intents
            .FromSqlInterpolated($"""
                SELECT * FROM intents
                WHERE tenant_id = {tenantId}
                  AND engagement_id = {engagementId}
                  AND id = {intentId}
                  AND status = 'Pending'
                FOR UPDATE
                """)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var intent = record.ToDomain();
        intent.Claim(workerId, claimedAtUtc);
        record.Status = intent.Status;
        record.ClaimedBy = intent.ClaimedBy;
        record.ClaimedAtUtc = intent.ClaimedAtUtc;
        record.Attempts = intent.Attempts;
        record.UpdatedAtUtc = intent.UpdatedAtUtc;
        record.Revision = intent.Revision;

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return intent;
    }

    public async Task<Intent?> ClaimNextAsync(
        string tenantId,
        Guid engagementId,
        string workerId,
        DateTimeOffset claimedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        dbContext.ChangeTracker.Clear();

        var record = await dbContext.Intents
            .FromSqlInterpolated($"""
                SELECT * FROM intents
                WHERE tenant_id = {tenantId}
                  AND engagement_id = {engagementId}
                  AND status = 'Pending'
                ORDER BY created_at_utc
                FOR UPDATE SKIP LOCKED
                LIMIT 1
                """)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var intent = record.ToDomain();
        intent.Claim(workerId, claimedAtUtc);
        record.Status = intent.Status;
        record.ClaimedBy = intent.ClaimedBy;
        record.ClaimedAtUtc = intent.ClaimedAtUtc;
        record.Attempts = intent.Attempts;
        record.UpdatedAtUtc = intent.UpdatedAtUtc;
        record.Revision = intent.Revision;

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return intent;
    }

    public async Task<int> RecoverStaleAsync(
        string tenantId,
        Guid engagementId,
        DateTimeOffset claimedBeforeUtc,
        int maxAttempts,
        DateTimeOffset recoveredAtUtc,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE intents
            SET status = 'Pending',
                claimed_by = NULL,
                claimed_at_utc = NULL,
                updated_at_utc = {recoveredAtUtc},
                revision = revision + 1
            WHERE tenant_id = {tenantId}
              AND engagement_id = {engagementId}
              AND status = 'Running'
              AND claimed_at_utc < {claimedBeforeUtc}
              AND attempts < {maxAttempts}
            """,
            cancellationToken).ConfigureAwait(false);
    }
}