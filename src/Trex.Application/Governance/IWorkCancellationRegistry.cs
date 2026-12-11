namespace Trex.Application.Governance;

/// <summary>
/// In-process registry used to propagate stops to active planner/worker/tool work quickly.
/// Durable stop state remains the source of truth across restarts.
/// </summary>
public interface IWorkCancellationRegistry
{
    WorkLease Register(string tenantId, Guid engagementId, Guid workId);

    void CancelEngagement(string tenantId, Guid engagementId);

    void CancelAll();

    /// <summary>Allows newly registered work after a global stop is cleared.</summary>
    void ClearAll();
}