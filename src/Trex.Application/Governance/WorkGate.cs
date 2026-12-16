using Trex.Application.Time;
using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>
/// Dispatch gate for any assessment work. It checks durable stops and the current RoE
/// window, registers a cancellable lease, and starts a watchdog that stops the engagement at
/// window expiry. The lease is registered before the final checks to close the stop/dispatch
/// race.
/// </summary>
public sealed class WorkGate
{
    private readonly KillSwitchService _killSwitch;
    private readonly IRoeRepository _roeRepository;
    private readonly IWorkCancellationRegistry _registry;
    private readonly IClock _clock;

    public WorkGate(
        KillSwitchService killSwitch,
        IRoeRepository roeRepository,
        IWorkCancellationRegistry registry,
        IClock clock)
    {
        _killSwitch = killSwitch ?? throw new ArgumentNullException(nameof(killSwitch));
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<WorkLease> AcquireAsync(
        string tenantId,
        Guid engagementId,
        Guid workId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var lease = _registry.Register(tenantId, engagementId, workId);

        try
        {
            ThrowIfCancelled(lease);

            await _killSwitch
                .EnsureNotStoppedAsync(tenantId, engagementId, cancellationToken)
                .ConfigureAwait(false);

            ThrowIfCancelled(lease);

            var now = _clock.UtcNow;
            var roe = await _roeRepository
                .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
                .ConfigureAwait(false);

            if (roe is null)
            {
                throw new WorkBlockedException(
                    "No approved Rules of Engagement is current for this engagement.");
            }

            if (!roe.IsValidAt(now))
            {
                if (now > roe.ValidUntilUtc)
                {
                    await _killSwitch
                        .StopEngagementBySystemAsync(
                            tenantId,
                            engagementId,
                            "Rules of Engagement window expired.",
                            correlationId,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                throw new WorkBlockedException(
                    $"Rules of Engagement '{roe.AuthorizationReference}' is not valid at {now:O}.");
            }

            ThrowIfCancelled(lease);
            StartExpiryWatchdog(lease, tenantId, engagementId, roe.ValidUntilUtc, correlationId);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Longest single wait handed to <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
    /// .NET rejects delays above <see cref="uint.MaxValue"/> - 1 milliseconds (about 49.7
    /// days), so longer RoE windows are waited out in chunks.
    /// </summary>
    private static readonly TimeSpan MaxWatchdogDelay = TimeSpan.FromDays(1);

    private void StartExpiryWatchdog(
        WorkLease lease,
        string tenantId,
        Guid engagementId,
        DateTimeOffset validUntilUtc,
        string correlationId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var remaining = validUntilUtc - _clock.UtcNow;
                while (remaining > TimeSpan.Zero)
                {
                    var chunk = remaining < MaxWatchdogDelay ? remaining : MaxWatchdogDelay;
                    await Task.Delay(chunk, lease.Token).ConfigureAwait(false);
                    remaining -= chunk;
                }

                if (lease.Token.IsCancellationRequested)
                {
                    return;
                }

                await _killSwitch
                    .StopEngagementBySystemAsync(
                        tenantId,
                        engagementId,
                        "Rules of Engagement window expired.",
                        correlationId)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The work ended or was stopped before expiry.
            }
            catch
            {
                // If durable stopping or auditing fails, at least cancel local work.
                _registry.CancelEngagement(tenantId, engagementId);
            }
        });
    }

    private static void ThrowIfCancelled(WorkLease lease)
    {
        if (lease.Token.IsCancellationRequested)
        {
            throw new WorkBlockedException("Work was stopped during dispatch.");
        }
    }
}