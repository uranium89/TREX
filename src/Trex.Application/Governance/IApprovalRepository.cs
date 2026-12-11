using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Persistence port for individual action approvals.</summary>
public interface IApprovalRepository
{
    Task<ApprovalRequest?> FindAsync(
        string tenantId,
        Guid approvalId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task AddAsync(ApprovalRequest approval, CancellationToken cancellationToken = default);

    Task SaveAsync(
        ApprovalRequest approval,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}