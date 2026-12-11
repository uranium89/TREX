using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>Tenant-scoped EF Core repository for engagement templates.</summary>
public sealed class EfEngagementTemplateRepository(TrexDbContext dbContext) : IEngagementTemplateRepository
{
    public async Task<EngagementTemplate?> FindAsync(
        string tenantId,
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EngagementTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(
                template => template.TenantId == tenantId && template.Id == templateId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<EngagementTemplate>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.EngagementTemplates
            .AsNoTracking()
            .Where(template => template.TenantId == tenantId)
            .OrderBy(template => template.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(EngagementTemplate engagementTemplate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engagementTemplate);

        dbContext.EngagementTemplates.Add(EngagementTemplateRecord.FromDomain(engagementTemplate));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        EngagementTemplate engagementTemplate,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engagementTemplate);

        var record = await dbContext.EngagementTemplates
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == engagementTemplate.TenantId && candidate.Id == engagementTemplate.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementTemplateNotFoundException(engagementTemplate.TenantId, engagementTemplate.Id);

        if (record.Revision != expectedRevision)
        {
            throw new EngagementTemplateConcurrencyException(
                engagementTemplate.Id,
                new InvalidOperationException("Stored revision does not match the expected revision."));
        }

        record.Name = engagementTemplate.Name;
        record.Version = engagementTemplate.Version;
        record.Revision = engagementTemplate.Revision;
        record.ModesJson = ActionPolicySerialization.SerializeModes(engagementTemplate.ActionPolicyDefaults);
        record.BudgetMaxActions = engagementTemplate.Budget?.MaxActions;
        record.BudgetMaxTokens = engagementTemplate.Budget?.MaxTokens;
        record.BudgetMaxDurationSeconds = engagementTemplate.Budget?.MaxDuration.TotalSeconds;
        record.RateLimitsJson = RoeSerialization.SerializeRateLimits(engagementTemplate.RateLimits);
        record.ToolProfilesJson = System.Text.Json.JsonSerializer.Serialize(engagementTemplate.ToolProfiles);
        record.UpdatedBy = engagementTemplate.UpdatedBy;
        record.UpdatedAtUtc = engagementTemplate.UpdatedAtUtc;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new EngagementTemplateConcurrencyException(engagementTemplate.Id, exception);
        }
    }
}