using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Domain.Agent;
using Trex.Domain.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// Read-only LLM call ledger derived from persisted, redacted Model traces plus budget usage.
/// No raw prompts or provider keys are returned.
/// </summary>
public sealed class EfLlmRecordingCatalog(TrexDbContext dbContext, TimeProvider timeProvider)
    : ILlmRecordingCatalog
{
    public async Task<LlmRecordingPage> SearchAsync(
        string tenantId,
        LlmRecordingQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 20 or 50 or 100 ? query.PageSize : 20;
        var source = dbContext.ExecutionTraces
            .AsNoTracking()
            .Where(trace => trace.TenantId == tenantId && trace.Source == TraceSource.Model);
        if (query.EngagementId is { } engagementId)
        {
            source = source.Where(trace => trace.EngagementId == engagementId);
        }

        if (!string.IsNullOrWhiteSpace(query.WorkerId))
        {
            source = source.Where(trace => trace.WorkerId.Contains(query.WorkerId));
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

        var items = records.Select(trace => new LlmCallRecordItem(
            trace.Id,
            trace.EngagementId,
            names.GetValueOrDefault(trace.EngagementId, string.Empty),
            trace.WorkerId,
            trace.IntentId?.ToString("D"),
            trace.Outcome.ToString(),
            trace.Content.Length <= 400 ? trace.Content : trace.Content[..400] + "…",
            trace.Truncated,
            trace.Provenance,
            trace.CreatedAtUtc)).ToArray();
        return new LlmRecordingPage(items, total, page, pageSize);
    }

    public async Task<LlmRecordingSummary> GetSummaryAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var modelCalls = await dbContext.ExecutionTraces
            .AsNoTracking()
            .LongCountAsync(
                trace => trace.TenantId == tenantId && trace.Source == TraceSource.Model,
                cancellationToken).ConfigureAwait(false);
        var failedCalls = await dbContext.ExecutionTraces
            .AsNoTracking()
            .LongCountAsync(
                trace => trace.TenantId == tenantId
                    && trace.Source == TraceSource.Model
                    && trace.Outcome == TraceOutcome.Failed,
                cancellationToken).ConfigureAwait(false);
        var tokens = await dbContext.BudgetUsages
            .AsNoTracking()
            .Where(usage => usage.TenantId == tenantId && usage.Scope == BudgetScope.Engagement)
            .Select(usage => (long?)usage.TokensUsed)
            .SumAsync(cancellationToken).ConfigureAwait(false) ?? 0;
        var workers = await dbContext.BudgetUsages
            .AsNoTracking()
            .LongCountAsync(
                usage => usage.TenantId == tenantId
                    && usage.Scope == BudgetScope.Worker
                    && usage.TokensUsed > 0,
                cancellationToken).ConfigureAwait(false);
        return new LlmRecordingSummary(
            modelCalls, failedCalls, tokens, workers, timeProvider.GetUtcNow());
    }
}