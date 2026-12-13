using System.Collections.Concurrent;

namespace Trex.Api.Mcp;

/// <summary>
/// In-memory sliding-window limiter for MCP requests, keyed by client IP + key hash. It bounds
/// spray/abuse of the endpoint; credential revocation/expiry remains the durable control.
/// </summary>
public sealed class McpRequestLimiter(TimeProvider timeProvider)
{
    private const int PermitLimit = 120;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, WindowState> _windows = new(StringComparer.Ordinal);

    public bool TryAcquire(string? clientIp, string keyHash, out TimeSpan retryAfter)
    {
        var key = $"{clientIp ?? "unknown"}|{keyHash}";
        var now = timeProvider.GetUtcNow();
        var state = _windows.AddOrUpdate(
            key,
            _ => new WindowState(1, now),
            (_, existing) => existing.WindowStart + Window <= now
                ? new WindowState(1, now)
                : existing with { Count = existing.Count + 1 });

        if (state.Count <= PermitLimit)
        {
            retryAfter = TimeSpan.Zero;
            return true;
        }

        retryAfter = state.WindowStart + Window - now;
        return false;
    }

    private sealed record WindowState(int Count, DateTimeOffset WindowStart);
}