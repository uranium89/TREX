using System.Net;

namespace Trex.Application.Sandbox;

/// <summary>
/// An explicitly operator-configured model endpoint. These are the only non-engagement
/// destinations the egress proxy may reach, and they are exact host/port pairs (never
/// wildcards or URL patterns).
/// </summary>
public sealed record ModelEndpoint
{
    private ModelEndpoint(string host, int port)
    {
        Host = host;
        Port = port;
    }

    public string Host { get; }

    public int Port { get; }

    public static ModelEndpoint Create(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host, nameof(host));
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        var trimmed = host.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('@', StringComparison.Ordinal)
            || trimmed.Contains('*', StringComparison.Ordinal)
            || trimmed.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(
                "A model endpoint must be one concrete host and port, not a URL or wildcard.",
                nameof(host));
        }

        return new ModelEndpoint(trimmed.ToLowerInvariant(), port);
    }
}

/// <summary>Operator configuration for destinations that are not engagement targets.</summary>
public sealed record ModelEndpointOptions
{
    public IReadOnlyList<ModelEndpoint> Endpoints { get; init; } = [];

    public bool IsConfigured(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var normalized = host.Trim().ToLowerInvariant();
        return Endpoints.Any(endpoint =>
            string.Equals(endpoint.Host, normalized, StringComparison.Ordinal)
            && endpoint.Port == port);
    }
}

/// <summary>
/// A fail-closed egress decision. <see cref="ConnectAddresses"/> is the address set resolved
/// at decision time; the proxy must connect to one of these addresses and must never
/// re-resolve the host after this decision.
/// </summary>
public sealed record EgressAuthorization(
    bool IsAllowed,
    string Reason,
    string DestinationKind,
    string RequestedHost,
    int RequestedPort,
    IReadOnlyList<IPAddress> ConnectAddresses,
    string? ScopeReference)
{
    public static EgressAuthorization Allow(
        string destinationKind,
        string host,
        int port,
        IReadOnlyList<IPAddress> addresses,
        string reason,
        string? scopeReference) =>
        new(true, reason, destinationKind, host, port, addresses, scopeReference);

    public static EgressAuthorization Deny(
        string destinationKind,
        string host,
        int port,
        string reason,
        string? scopeReference = null) =>
        new(false, reason, destinationKind, host, port, [], scopeReference);
}

/// <summary>
/// Authorizes one egress connection. Implementations must resolve DNS at decision time,
/// audit every allow and deny with a reason, and fail closed (throw) if audit is unavailable.
/// </summary>
public interface IEgressAuthorizer
{
    Task<EgressAuthorization> AuthorizeAsync(
        string tenantId,
        Guid engagementId,
        string host,
        int port,
        string correlationId,
        CancellationToken cancellationToken = default);
}