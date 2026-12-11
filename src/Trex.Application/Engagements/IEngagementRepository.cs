using Trex.Domain.Engagements;

namespace Trex.Application.Engagements;

/// <summary>Persistence port for engagements. Implementations enforce tenant scoping.</summary>
public interface IEngagementRepository
{
    Task<Engagement?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Engagement>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default);

    /// <summary>Persists a transition, failing if the stored version differs from expected.</summary>
    Task SaveAsync(
        Engagement engagement,
        long expectedVersion,
        CancellationToken cancellationToken = default);
}