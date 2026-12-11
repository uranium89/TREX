using System.Collections.Concurrent;

namespace Trex.Application.Governance;

/// <summary>
/// Thread-safe in-process cancellation registry. A global stop marks the registry so leases
/// registered afterwards are immediately cancelled as well.
/// </summary>
public sealed class InMemoryWorkCancellationRegistry : IWorkCancellationRegistry
{
    private readonly ConcurrentDictionary<Guid, Registration> _leases = new();
    private readonly object _gate = new();
    private bool _globalStopped;

    public WorkLease Register(string tenantId, Guid engagementId, Guid workId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (engagementId == Guid.Empty)
        {
            throw new ArgumentException("An engagement id is required.", nameof(engagementId));
        }

        var registration = new Registration(tenantId, engagementId, new CancellationTokenSource());
        lock (_gate)
        {
            if (_globalStopped)
            {
                registration.Source.Cancel();
            }

            _leases[workId] = registration;
        }

        return new WorkLease(
            workId,
            () => DisposeRegistration(workId),
            registration.Source.Token);
    }

    public void CancelEngagement(string tenantId, Guid engagementId)
    {
        var matches = _leases.Values
            .Where(registration => string.Equals(registration.TenantId, tenantId, StringComparison.Ordinal)
                && registration.EngagementId == engagementId)
            .ToArray();

        foreach (var registration in matches)
        {
            registration.Source.Cancel();
        }
    }

    public void CancelAll()
    {
        Registration[] all;
        lock (_gate)
        {
            _globalStopped = true;
            all = _leases.Values.ToArray();
        }

        foreach (var registration in all)
        {
            registration.Source.Cancel();
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            _globalStopped = false;
        }
    }

    private void DisposeRegistration(Guid workId)
    {
        if (_leases.TryRemove(workId, out var registration))
        {
            registration.Source.Dispose();
        }
    }

    private sealed record Registration(
        string TenantId,
        Guid EngagementId,
        CancellationTokenSource Source);
}