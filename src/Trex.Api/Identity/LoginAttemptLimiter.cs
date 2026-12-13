using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Trex.Api.Identity;

/// <summary>
/// In-memory fixed-window limiter for account login, keyed by client IP + normalized email.
/// Account lockout remains the durable per-email control; this limiter stops rapid spraying.
/// </summary>
public sealed class LoginAttemptLimiter(TimeProvider timeProvider)
{
    private const int PermitLimit = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, WindowState> _windows = new(StringComparer.Ordinal);

    public bool TryAcquire(string? clientIp, string email, out TimeSpan retryAfter)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        var key = $"{clientIp ?? "unknown"}|{hash}";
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