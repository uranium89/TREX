namespace Trex.Application.Governance;

/// <summary>
/// A cancellable unit of work. The token is cancelled on an engagement stop, a global stop,
/// or RoE window expiry. Disposing the lease unregisters the work.
/// </summary>
public sealed class WorkLease : IDisposable
{
    private readonly Action _dispose;
    private bool _disposed;

    internal WorkLease(Guid workId, Action dispose, CancellationToken token)
    {
        WorkId = workId;
        Token = token;
        _dispose = dispose;
    }

    public Guid WorkId { get; }

    public CancellationToken Token { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dispose();
    }
}