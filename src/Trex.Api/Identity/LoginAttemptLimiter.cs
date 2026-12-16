using System.Security.Cryptography;
using System.Text;

namespace Trex.Api.Identity;

/// <summary>
/// In-memory fixed-window limiter for credential attempts. It enforces three independent
/// partitions - per real client, per account and global - so spraying one password across
/// many accounts and hammering one account from many clients are both bounded. Account
/// lockout remains the durable per-email control.
/// </summary>
public sealed class LoginAttemptLimiter(TimeProvider timeProvider)
{
    public const int PerClientLimit = 60;
    public const int PerAccountLimit = 10;
    public const int GlobalLimit = 300;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly FixedWindowRateLimiter _limiter = new(timeProvider);

    public bool TryAcquire(string? clientIp, string account, out TimeSpan retryAfter)
    {
        var accountHash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(account.Trim().ToLowerInvariant())));

        if (!_limiter.TryAcquire($"client|{clientIp ?? "unknown"}", PerClientLimit, Window, out retryAfter))
        {
            return false;
        }

        if (!_limiter.TryAcquire($"account|{accountHash}", PerAccountLimit, Window, out retryAfter))
        {
            return false;
        }

        return _limiter.TryAcquire("global", GlobalLimit, Window, out retryAfter);
    }
}