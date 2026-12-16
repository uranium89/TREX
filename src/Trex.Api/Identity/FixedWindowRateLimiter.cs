using System.Collections.Concurrent;

namespace Trex.Api.Identity;

/// <summary>
/// In-memory fixed-window limiter with idle eviction. Every key is an independent
/// partition, so callers can enforce per-client, per-account and global limits from one
/// instance while the map stays bounded.
/// </summary>
public sealed class FixedWindowRateLimiter(TimeProvider timeProvider)
{
    private readonly ConcurrentDictionary<string, WindowState> _windows = new(StringComparer.Ordinal);
    private long _lastSweepUtcTicks;

    public bool TryAcquire(string key, int permitLimit, TimeSpan window, out TimeSpan retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(permitLimit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);

        var now = timeProvider.GetUtcNow();
        Sweep(now, window);
        var state = _windows.AddOrUpdate(
            key,
            _ => new WindowState(1, now),
            (_, existing) => existing.WindowStart + window <= now
                ? new WindowState(1, now)
                : existing with { Count = existing.Count + 1 });

        if (state.Count <= permitLimit)
        {
            retryAfter = TimeSpan.Zero;
            return true;
        }

        retryAfter = state.WindowStart + window - now;
        return false;
    }

    private void Sweep(DateTimeOffset now, TimeSpan window)
    {
        // At most one sweep per window: expired partitions are dropped so a spray with
        // random keys cannot grow the map forever.
        var last = Interlocked.Read(ref _lastSweepUtcTicks);
        if (now.UtcTicks - last < window.Ticks
            || Interlocked.CompareExchange(ref _lastSweepUtcTicks, now.UtcTicks, last) != last)
        {
            return;
        }

        foreach (var (key, state) in _windows)
        {
            if (state.WindowStart + window <= now)
            {
                _windows.TryRemove(key, out _);
            }
        }
    }

    private sealed record WindowState(int Count, DateTimeOffset WindowStart);
}