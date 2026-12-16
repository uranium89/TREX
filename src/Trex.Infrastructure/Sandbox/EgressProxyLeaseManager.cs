using System.Security.Cryptography;

using Trex.Application.Sandbox;

namespace Trex.Infrastructure.Sandbox;

/// <summary>
/// Creates a dedicated egress proxy for the duration of one governed tool execution. The
/// proxy is bound to a single tenant/engagement and every destination is authorized by
/// <see cref="IEgressAuthorizer"/>; disposing the lease stops the listener.
/// </summary>
public sealed class EgressProxyLeaseManager(
    IEgressAuthorizer authorizer,
    SandboxExecutionOptions options)
{
    private readonly IEgressAuthorizer _authorizer =
        authorizer ?? throw new ArgumentNullException(nameof(authorizer));
    private readonly SandboxExecutionOptions _options =
        (options ?? throw new ArgumentNullException(nameof(options))).EnsureValid();

    public EgressProxyLease Acquire(
        string tenantId,
        Guid engagementId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        if (engagementId == Guid.Empty)
        {
            throw new ArgumentException("The egress proxy requires an engagement id.", nameof(engagementId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId, nameof(correlationId));
        cancellationToken.ThrowIfCancellationRequested();

        // One secret per lease: only the container started for this execution learns it,
        // and the proxy refuses every other client.
        var credential = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var proxy = new EgressProxyServer(
            _authorizer,
            new EgressProxyOptions
            {
                TenantId = tenantId.Trim(),
                EngagementId = engagementId,
                CorrelationId = correlationId.Trim(),
                BindAddress = _options.ProxyBindAddress,
                Port = 0,
                RequiredCredential = credential
            });
        proxy.Start();
        return new EgressProxyLease(proxy, _options.ContainerProxyHost, credential);
    }
}

/// <summary>
/// A started proxy listener. <see cref="ProxyUrl"/> is the address handed to sandboxed
/// containers; <see cref="Server"/> exposes the loopback endpoint for tests and diagnostics.
/// </summary>
public sealed class EgressProxyLease : IAsyncDisposable
{
    private readonly string _containerProxyHost;
    private readonly string _credential;

    internal EgressProxyLease(
        EgressProxyServer server,
        string containerProxyHost,
        string credential)
    {
        Server = server;
        _containerProxyHost = containerProxyHost;
        _credential = credential;
    }

    public EgressProxyServer Server { get; }

    /// <summary>Proxy URL including the per-lease credential, for container env vars only.</summary>
    public string ProxyUrl =>
        $"http://lease:{_credential}@{_containerProxyHost}:{Server.Endpoint!.Port}";

    public ValueTask DisposeAsync() => Server.DisposeAsync();
}