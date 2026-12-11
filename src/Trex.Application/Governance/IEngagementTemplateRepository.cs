using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Persistence port for reusable engagement templates.</summary>
public interface IEngagementTemplateRepository
{
    Task<EngagementTemplate?> FindAsync(
        string tenantId,
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EngagementTemplate>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(EngagementTemplate engagementTemplate, CancellationToken cancellationToken = default);

    Task SaveAsync(
        EngagementTemplate engagementTemplate,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}