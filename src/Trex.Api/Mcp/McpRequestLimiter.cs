using Trex.Api.Identity;

namespace Trex.Api.Mcp;

/// <summary>
/// In-memory fixed-window limiter for MCP requests: one partition per client IP (checked
/// before key validation) and one per validated key hash. It bounds spray/abuse of the
/// endpoint; credential revocation/expiry remains the durable control.
/// </summary>
public sealed class McpRequestLimiter(TimeProvider timeProvider)
{
    public const int PerClientLimit = 120;
    public const int PerKeyLimit = 120;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly FixedWindowRateLimiter _limiter = new(timeProvider);

    public bool TryAcquireForClient(string? clientIp, out TimeSpan retryAfter) =>
        _limiter.TryAcquire($"mcp-client|{clientIp ?? "unknown"}", PerClientLimit, Window, out retryAfter);

    public bool TryAcquireForKey(string keyHash, out TimeSpan retryAfter) =>
        _limiter.TryAcquire($"mcp-key|{keyHash}", PerKeyLimit, Window, out retryAfter);
}