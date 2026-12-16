using System.Security.Cryptography;
using System.Text;

namespace Trex.Api.Identity;

/// <summary>
/// In-memory fixed-window limiter for credential attempts. Each operation scope enforces
/// independent per-client and global partitions, and password attempts also share one
/// per-account partition, so spraying one password across many accounts and hammering one
/// account from many clients are both bounded. Account lockout remains the durable
/// per-email control.
/// </summary>
public sealed class LoginAttemptLimiter(TimeProvider timeProvider)
{
    public const int PerClientLimit = 60;
    public const int PerAccountLimit = 10;
    public const int GlobalLimit = 300;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly FixedWindowRateLimiter _limiter = new(timeProvider);

    /// <param name="scope">Independent operation, for example <c>login</c> or <c>oidc</c>.</param>
    /// <param name="clientIp">Real client address, after trusted forwarded headers.</param>
    /// <param name="account">Account the attempt targets; null skips the account partition.</param>
    /// <param name="retryAfter">How long to wait when the attempt is refused.</param>
    public bool TryAcquire(string scope, string? clientIp, string? account, out TimeSpan retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        if (!_limiter.TryAcquire(
                $"client|{scope}|{clientIp ?? "unknown"}", PerClientLimit, Window, out retryAfter))
        {
            return false;
        }

        if (account is not null)
        {
            var accountHash = Convert.ToHexStringLower(
                SHA256.HashData(Encoding.UTF8.GetBytes(account.Trim().ToLowerInvariant())));
            if (!_limiter.TryAcquire($"account|{accountHash}", PerAccountLimit, Window, out retryAfter))
            {
                return false;
            }
        }

        return _limiter.TryAcquire($"global|{scope}", GlobalLimit, Window, out retryAfter);
    }
}
