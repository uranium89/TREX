namespace Trex.Application.Evidence;

public sealed record SharedBrowserStatusView(bool Enabled);

public sealed record SharedBrowserSessionView(
    Guid Id,
    Guid EngagementId,
    string TargetHost,
    int TargetPort,
    string State,
    string StartedBy,
    DateTimeOffset StartedAtUtc,
    string? LockedBy,
    DateTimeOffset? LockExpiresAtUtc);

public sealed record SharedBrowserLock(
    Guid SessionId,
    string ActorId,
    DateTimeOffset ExpiresAtUtc);

public interface ISharedBrowserLockStore
{
    SharedBrowserLock? Acquire(Guid sessionId, string actorId, TimeSpan duration);

    bool Release(Guid sessionId, string actorId);

    SharedBrowserLock? Find(Guid sessionId);
}