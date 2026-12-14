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
}