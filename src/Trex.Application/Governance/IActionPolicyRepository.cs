using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Persistence port for per-engagement action policies.</summary>
public interface IActionPolicyRepository
{
    Task<ActionPolicy?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task AddAsync(ActionPolicy policy, CancellationToken cancellationToken = default);

    Task SaveAsync(
        ActionPolicy policy,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}