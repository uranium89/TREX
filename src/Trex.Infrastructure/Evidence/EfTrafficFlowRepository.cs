using Microsoft.EntityFrameworkCore;

using Trex.Application.Evidence;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Evidence;

public sealed class EfTrafficFlowRepository(TrexDbContext dbContext) : ITrafficFlowRepository
{
    public async Task AddRangeAsync(
        IReadOnlyList<RecordedHttpFlow> flows,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(flows);
        dbContext.RecordedHttpFlows.AddRange(flows.Select(RecordedHttpFlowRecord.FromDomain));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TrafficFlowPage> SearchAsync(
        string tenantId,
        TrafficFlowQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 20 or 50 or 100 ? query.PageSize : 50;
        var source = dbContext.RecordedHttpFlows
            .AsNoTracking()
            .Where(flow => flow.TenantId == tenantId);

        if (query.EngagementId is { } engagementId)
        {
            source = source.Where(flow => flow.EngagementId == engagementId);
        }

        if (!string.IsNullOrWhiteSpace(query.Host))
        {
            var host = query.Host.Trim();
            source = source.Where(flow => flow.Host.Contains(host));
        }

        if (!string.IsNullOrWhiteSpace(query.Method))
        {
            var method = query.Method.Trim().ToUpperInvariant();
            source = source.Where(flow => flow.Method == method);
        }

        if (!string.IsNullOrWhiteSpace(query.Path))
        {
            var path = query.Path.Trim();
            source = source.Where(flow => flow.Path.Contains(path));
        }

        if (!string.IsNullOrWhiteSpace(query.BodyKeyword))
        {
            var keyword = query.BodyKeyword.Trim();
            source = source.Where(flow =>
                flow.RedactedRequestBodyPreview.Contains(keyword)
                || flow.RedactedResponseBodyPreview.Contains(keyword));
        }

        if (query.Status is { } status)
        {
            source = source.Where(flow => flow.StatusCode == status);
        }
        else if (!string.IsNullOrWhiteSpace(query.StatusClass))
        {
            source = query.StatusClass.Trim() switch
            {
                "2xx" => source.Where(flow => flow.StatusCode >= 200 && flow.StatusCode < 300),
                "3xx" => source.Where(flow => flow.StatusCode >= 300 && flow.StatusCode < 400),
                "4xx" => source.Where(flow => flow.StatusCode >= 400 && flow.StatusCode < 500),
                "5xx" => source.Where(flow => flow.StatusCode >= 500),
                _ => source
            };
        }

        if (query.MinBytes is { } minBytes)
        {
            source = source.Where(flow => flow.ResponseSizeBytes >= minBytes);
        }

        if (query.MaxBytes is { } maxBytes)
        {
            source = source.Where(flow => flow.ResponseSizeBytes <= maxBytes);
        }

        var total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await source
            .OrderByDescending(flow => flow.TimestampUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new TrafficFlowPage(
            items.Select(record => record.ToDomain()).ToArray(),
            total,
            page,
            pageSize);
    }

    public async Task<RecordedHttpFlow?> FindAsync(
        string tenantId,
        Guid flowId,
        CancellationToken cancellationToken = default) =>
        (await dbContext.RecordedHttpFlows
            .AsNoTracking()
            .FirstOrDefaultAsync(
                flow => flow.TenantId == tenantId && flow.Id == flowId,
                cancellationToken)
            .ConfigureAwait(false))?.ToDomain();

    public async Task SaveAsync(
        RecordedHttpFlow flow,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.RecordedHttpFlows
            .FirstOrDefaultAsync(
                item => item.TenantId == flow.TenantId && item.Id == flow.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Traffic flow no longer exists.");
        record.EvidenceId = flow.EvidenceId;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<int> DeleteByHostAsync(
        string tenantId,
        string host,
        CancellationToken cancellationToken = default)
    {
        var exact = host.Trim();
        return dbContext.RecordedHttpFlows
            .Where(flow => flow.TenantId == tenantId && flow.Host == exact)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public Task<int> PurgeAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        dbContext.RecordedHttpFlows
            .Where(flow => flow.TenantId == tenantId)
            .ExecuteDeleteAsync(cancellationToken);

    public Task<long> CountAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        dbContext.RecordedHttpFlows
            .LongCountAsync(flow => flow.TenantId == tenantId, cancellationToken);

    public async Task<IReadOnlyList<RecordedHttpFlow>> ListAsync(
        string tenantId,
        IReadOnlyList<Guid> flowIds,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.RecordedHttpFlows
            .AsNoTracking()
            .Where(flow => flow.TenantId == tenantId && flowIds.Contains(flow.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<IReadOnlyList<Guid>> ListEngagementIdsAsync(
        string tenantId,
        string? host,
        CancellationToken cancellationToken = default)
    {
        var source = dbContext.RecordedHttpFlows
            .AsNoTracking()
            .Where(flow => flow.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(host))
        {
            var exact = host.Trim();
            source = source.Where(flow => flow.Host == exact);
        }

        return await source
            .Select(flow => flow.EngagementId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}