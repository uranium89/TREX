namespace Trex.Infrastructure.Sandbox;

/// <summary>
/// Docker runtime settings. The executable is deliberately configurable for test agents but
/// there is no local-process fallback: if Docker is unavailable creation fails explicitly.
/// </summary>
public sealed record DockerSandboxOptions
{
    public string DockerExecutable { get; init; } = "docker";

    /// <summary>Prefix for the dedicated per-engagement bridge network.</summary>
    public string NetworkPrefix { get; init; } = "trex-net";

    /// <summary>Identity used for every sandbox process. Never root.</summary>
    public string NonRootUser { get; init; } = "65534:65534";

    /// <summary>Writable tmpfs size; the root filesystem stays read-only.</summary>
    public string TemporaryFileSystemSize { get; init; } = "64m";

    /// <summary>Timeout for short Docker control commands.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public bool UseReadOnlyRootFilesystem { get; init; } = true;

    /// <summary>Host alias injected into sandbox containers that must reach the egress proxy.</summary>
    public string HostGatewayAlias { get; init; } = "host.docker.internal";

    /// <summary>
    /// Create the engagement network without a default route so sandboxes cannot bypass the
    /// egress proxy. A proxy must be attached to the same network to provide connectivity.
    /// </summary>
    public bool UseInternalNetwork { get; init; } = true;

    /// <summary>
    /// Rejects settings that would weaken the sandbox. Safety options are configuration, so a
    /// future binding cannot silently turn them off.
    /// </summary>
    public DockerSandboxOptions Validate()
    {
        var parts = NonRootUser.Split(':');
        if (parts.Length != 2
            || !uint.TryParse(parts[0], out var uid)
            || !uint.TryParse(parts[1], out var gid))
        {
            throw new InvalidOperationException(
                "Sandbox user must be a numeric 'uid:gid' pair.");
        }

        if (uid == 0 || gid == 0)
        {
            throw new InvalidOperationException("Sandbox processes must never run as root.");
        }

        if (!UseReadOnlyRootFilesystem)
        {
            throw new InvalidOperationException("The sandbox root filesystem must be read-only.");
        }

        if (!UseInternalNetwork)
        {
            throw new InvalidOperationException(
                "The sandbox network must be internal so egress goes through the proxy.");
        }

        if (string.IsNullOrWhiteSpace(TemporaryFileSystemSize))
        {
            throw new InvalidOperationException("The sandbox tmpfs size must be configured.");
        }

        return this;
    }
}