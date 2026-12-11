using Microsoft.EntityFrameworkCore;

using Trex.Application.Agent;
using Trex.Domain.Agent;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Agent;

public sealed class EfTraceRepository(TrexDbContext dbContext) : ITraceRepository
{
    public async Task AddAsync(ExecutionTrace trace, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trace);
        dbContext.ExecutionTraces.Add(ExecutionTraceRecord.FromDomain(trace));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TraceRepositoryPage> SearchAsync(
        string tenantId,
        Guid engagementId,
        TraceSearchQuery query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var traces = dbContext.ExecutionTraces
            .AsNoTracking()
            .Where(trace => trace.TenantId == tenantId && trace.EngagementId == engagementId);

        if (query.IntentId is not null)
        {
            traces = traces.Where(trace => trace.IntentId == query.IntentId);
        }

        if (!string.IsNullOrWhiteSpace(query.WorkerId))
        {
            traces = traces.Where(trace => trace.WorkerId == query.WorkerId);
        }

        if (!string.IsNullOrWhiteSpace(query.Tool))
        {
            traces = traces.Where(trace => trace.ToolName == query.Tool);
        }

        if (query.Source is not null)
        {
            traces = traces.Where(trace => trace.Source == query.Source);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            traces = traces.Where(trace => EF.Functions.ILike(trace.Content, $"%{query.Search}%"));
        }

        if (query.Before is not null)
        {
            traces = traces.Where(trace => trace.CreatedAtUtc < query.Before);
        }

        var records = await traces
            .OrderByDescending(trace => trace.CreatedAtUtc)
            .ThenByDescending(trace => trace.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var hasMore = records.Count > limit;
        return new TraceRepositoryPage(
            records.Take(limit).Select(record => record.ToDomain()).ToArray(),
            hasMore);
    }

    public async Task<ExecutionTrace?> GetAsync(
        string tenantId,
        Guid engagementId,
        Guid traceId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ExecutionTraces
            .AsNoTracking()
            .FirstOrDefaultAsync(
                trace => trace.TenantId == tenantId
                    && trace.EngagementId == engagementId
                    && trace.Id == traceId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public Task<int> PurgeExpiredAsync(
        string tenantId,
        Guid engagementId,
        DateTimeOffset beforeUtc,
        CancellationToken cancellationToken = default) =>
        dbContext.ExecutionTraces
            .Where(trace => trace.TenantId == tenantId
                && trace.EngagementId == engagementId
                && trace.ExpiresAtUtc <= beforeUtc)
            .ExecuteDeleteAsync(cancellationToken);
}