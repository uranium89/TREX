using System.Collections.Concurrent;

using Trex.Application.Evidence;

namespace Trex.Infrastructure.Evidence;

/// <summary>Ephemeral operator takeover locks. Expiry is enforced on every read.</summary>
public sealed class InMemorySharedBrowserLockStore(TimeProvider timeProvider)
    : ISharedBrowserLockStore
{
    private readonly ConcurrentDictionary<Guid, SharedBrowserLock> _locks = new();

    public SharedBrowserLock? Acquire(Guid sessionId, string actorId, TimeSpan duration)
    {
        var now = timeProvider.GetUtcNow();
        var candidate = new SharedBrowserLock(sessionId, actorId, now.Add(duration));
        return _locks.AddOrUpdate(
            sessionId,
            candidate,
            (_, existing) => existing.ExpiresAtUtc > now && existing.ActorId != actorId
                ? existing
                : candidate) is { } current
            && current.ExpiresAtUtc > now
            && current.ActorId == actorId
            ? current
            : null;
    }

    public bool Release(Guid sessionId, string actorId)
    {
        if (_locks.TryGetValue(sessionId, out var current)
            && current.ActorId == actorId)
        {
            _locks.TryRemove(sessionId, out _);
            return true;
        }

        return false;
    }

    public SharedBrowserLock? Find(Guid sessionId) =>
        _locks.TryGetValue(sessionId, out var current)
        && current.ExpiresAtUtc > timeProvider.GetUtcNow()
            ? current
            : null;
}