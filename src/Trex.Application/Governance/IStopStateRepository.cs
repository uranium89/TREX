using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Durable persistence port for global and per-engagement stop state.</summary>
public interface IStopStateRepository
{
    Task<StopState?> FindAsync(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task AddAsync(StopState state, CancellationToken cancellationToken = default);

    Task SaveAsync(
        StopState state,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}