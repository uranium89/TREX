using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Persistence port for versioned Rules of Engagement records.</summary>
public interface IRoeRepository
{
    Task<RulesOfEngagement?> FindAsync(
        string tenantId,
        Guid engagementId,
        int version,
        CancellationToken cancellationToken = default);

    Task<RulesOfEngagement?> FindLatestAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<RulesOfEngagement?> FindCurrentApprovedAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default);

    Task SaveAsync(
        RulesOfEngagement roe,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}