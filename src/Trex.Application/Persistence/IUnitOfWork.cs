namespace Trex.Application.Persistence;

/// <summary>
/// Ambient transaction boundary for use cases that write through more than one repository.
/// Implementations share one persistence context per scope so a failed step rolls back every
/// write in the unit instead of leaving a partially staged engagement behind.
/// </summary>
public interface IUnitOfWork
{
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default);
}

public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken = default);
}