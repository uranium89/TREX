using Microsoft.EntityFrameworkCore;

using Trex.Application.Tools;
using Trex.Domain.Agent;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Tools;

/// <summary>
/// Read-only tool-run ledger over persisted, redacted Tool traces. Sandbox arguments and
/// output are already bounded/redacted by the capture path; no execution is possible here.
/// </summary>
public sealed class EfToolExecutionCatalog(TrexDbContext dbContext) : IToolExecutionCatalog
{
    public async Task<ToolExecutionPage> SearchAsync(
        string tenantId,
        ToolExecutionQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 25 or 50 or 100 ? query.PageSize : 25;
        var source = dbContext.ExecutionTraces
            .AsNoTracking()
            .Where(trace => trace.TenantId == tenantId && trace.Source == TraceSource.Tool);

        if (query.EngagementId is { } engagementId)
        {
            source = source.Where(trace => trace.EngagementId == engagementId);
        }

        if (!string.IsNullOrWhiteSpace(query.Tool))
        {
            var tool = query.Tool.Trim();
            source = source.Where(trace =>
                trace.ToolName != null && trace.ToolName.Contains(tool));
        }

        if (!string.IsNullOrWhiteSpace(query.Status)
            && Enum.TryParse<TraceOutcome>(query.Status, true, out var status))
        {
            source = source.Where(trace => trace.Outcome == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var search = query.Q.Trim();
            source = source.Where(trace =>
                trace.Content.Contains(search) || trace.Provenance.Contains(search));
        }

        var total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
        var records = await source
            .OrderByDescending(trace => trace.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var engagementIds = records.Select(trace => trace.EngagementId).Distinct().ToArray();
        var names = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId
                && engagementIds.Contains(engagement.Id))
            .ToDictionaryAsync(engagement => engagement.Id, engagement => engagement.Name, cancellationToken)
            .ConfigureAwait(false);

        var items = records.Select(trace => new ToolExecutionItem(
            trace.Id,
            trace.EngagementId,
            names.GetValueOrDefault(trace.EngagementId, string.Empty),
            trace.IntentId,
            trace.ToolName ?? "unknown",
            trace.Outcome.ToString(),
            ExtractTarget(trace.Provenance),
            ExtractInt(trace.Provenance, "exit"),
            ExtractLong(trace.Provenance, "durationMs"),
            ExtractValue(trace.Provenance, "image"),
            ExtractValue(trace.Provenance, "args") ?? string.Empty,
            trace.Content.Length <= 500 ? trace.Content : trace.Content[..500] + "…",
            trace.CreatedAtUtc)).ToArray();
        return new ToolExecutionPage(items, total, page, pageSize);
    }

    private static string ExtractTarget(string provenance) =>
        ExtractValue(provenance, "target") ?? "—";

    private static string? ExtractValue(string provenance, string key)
    {
        foreach (var part in provenance.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && string.Equals(pair[0].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                return pair[1].Trim();
            }
        }

        return null;
    }

    private static int? ExtractInt(string provenance, string key) =>
        int.TryParse(ExtractValue(provenance, key), out var value) ? value : null;

    private static long? ExtractLong(string provenance, string key) =>
        long.TryParse(ExtractValue(provenance, key), out var value) ? value : null;
}