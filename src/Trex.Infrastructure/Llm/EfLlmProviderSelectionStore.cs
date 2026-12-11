using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Llm;

/// <summary>Durable per-intent provider selection so failover decisions survive restart.</summary>
public sealed class EfLlmProviderSelectionStore(TrexDbContext dbContext) : ILlmProviderSelectionStore
{
    public async Task<string?> FindAsync(
        string tenantId,
        Guid engagementId,
        string intentId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.LlmProviderSelections
            .AsNoTracking()
            .FirstOrDefaultAsync(
                selection => selection.TenantId == tenantId
                    && selection.EngagementId == engagementId
                    && selection.IntentId == intentId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.Provider;
    }

    public async Task SetAsync(
        string tenantId,
        Guid engagementId,
        string intentId,
        string provider,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.LlmProviderSelections
            .FirstOrDefaultAsync(
                selection => selection.TenantId == tenantId
                    && selection.EngagementId == engagementId
                    && selection.IntentId == intentId,
                cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            dbContext.LlmProviderSelections.Add(new LlmProviderSelectionRecord
            {
                TenantId = tenantId,
                EngagementId = engagementId,
                IntentId = intentId,
                Provider = provider,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            record.Provider = provider;
            record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}