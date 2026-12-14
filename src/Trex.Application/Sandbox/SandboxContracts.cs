using System.Globalization;
using System.Text.RegularExpressions;

namespace Trex.Application.Sandbox;

/// <summary>
/// An immutable container image reference. Tool images must be pinned by digest so a mutable
/// tag cannot change the bytes that execute during an assessment.
/// </summary>
public sealed partial record SandboxImage
{
    private SandboxImage(string repository, string digest)
    {
        Repository = repository;
        Digest = digest;
    }

    public string Repository { get; }

    /// <summary>Lower-case <c>sha256:&lt;64 hex&gt;</c> content digest.</summary>
    public string Digest { get; }

    public string Reference => string.Create(
        CultureInfo.InvariantCulture,
        $"{Repository}@{Digest}");

    public static SandboxImage Create(string repository, string digest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository, nameof(repository));
        ArgumentException.ThrowIfNullOrWhiteSpace(digest, nameof(digest));

        var trimmedRepository = repository.Trim();
        if (trimmedRepository.Contains('@', StringComparison.Ordinal)
            || trimmedRepository.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(
                "An image repository must not contain a tag, digest, or whitespace.",
                nameof(repository));
        }

        var trimmedDigest = digest.Trim().ToLowerInvariant();
        if (trimmedDigest.Length != 71
            || !trimmedDigest.StartsWith("sha256:", StringComparison.Ordinal)
            || !trimmedDigest.AsSpan(7).ContainsOnlyHex())
        {
            throw new ArgumentException(
                "An image digest must be sha256 followed by 64 hexadecimal characters.",
                nameof(digest));
        }

        return new SandboxImage(trimmedRepository, trimmedDigest);
    }

    public static SandboxImage Parse(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference, nameof(reference));
        var separator = reference.IndexOf('@', StringComparison.Ordinal);
        if (separator <= 0)
        {
            throw new ArgumentException(
                "A sandbox image must be pinned as repository@sha256:<digest>.",
                nameof(reference));
        }

        return Create(reference[..separator], reference[(separator + 1)..]);
    }
}

internal static class HexSpanExtensions
{
    public static bool ContainsOnlyHex(this ReadOnlySpan<char> value)
    {
        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Hard resource bounds applied to every sandbox execution.</summary>
public sealed record SandboxLimits
{
    public const int MinimumCpuMilliCores = 100;
    public const int MaximumCpuMilliCores = 16_000;
    public const long MinimumMemoryBytes = 32L * 1024 * 1024;
    public const long MaximumMemoryBytes = 16L * 1024 * 1024 * 1024;
    public const int MinimumPidLimit = 16;
    public const int MaximumPidLimit = 4096;

    public SandboxLimits(int cpuMilliCores, long memoryBytes, int pidLimit, TimeSpan wallClock)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cpuMilliCores, MinimumCpuMilliCores);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cpuMilliCores, MaximumCpuMilliCores);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryBytes, MinimumMemoryBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(memoryBytes, MaximumMemoryBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(pidLimit, MinimumPidLimit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pidLimit, MaximumPidLimit);
        if (wallClock <= TimeSpan.Zero || wallClock > TimeSpan.FromHours(1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(wallClock),
                "The sandbox wall-clock limit must be between zero and one hour.");
        }

        CpuMilliCores = cpuMilliCores;
        MemoryBytes = memoryBytes;
        PidLimit = pidLimit;
        WallClock = wallClock;
    }

    public int CpuMilliCores { get; }

    public long MemoryBytes { get; }

    public int PidLimit { get; }

    public TimeSpan WallClock { get; }

    public static SandboxLimits Default { get; } = new(
        cpuMilliCores: 500,
        memoryBytes: 256L * 1024 * 1024,
        pidLimit: 128,
        wallClock: TimeSpan.FromSeconds(60));
}

/// <summary>Everything needed to create one engagement-scoped sandbox.</summary>
public sealed partial record SandboxSpec
{
    public const int DefaultMaxOutputBytes = 256 * 1024;
    public const int MaximumMaxOutputBytes = 4 * 1024 * 1024;

    public SandboxSpec(
        string tenantId,
        Guid engagementId,
        SandboxImage image,
        IReadOnlyDictionary<string, string>? environment = null,
        SandboxLimits? limits = null,
        int maxOutputBytes = DefaultMaxOutputBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentNullException.ThrowIfNull(image);

        if (engagementId == Guid.Empty)
        {
            throw new ArgumentException("A sandbox requires an engagement id.", nameof(engagementId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxOutputBytes, 1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxOutputBytes, MaximumMaxOutputBytes);

        var env = environment ?? new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in env)
        {
            if (!EnvironmentNamePattern().IsMatch(key))
            {
                throw new ArgumentException(
                    $"Environment variable name '{key}' is invalid.",
                    nameof(environment));
            }

            if (value is null)
            {
                throw new ArgumentException(
                    $"Environment variable '{key}' has a null value.",
                    nameof(environment));
            }
        }

        TenantId = tenantId.Trim();
        EngagementId = engagementId;
        Image = image;
        Environment = new Dictionary<string, string>(env, StringComparer.Ordinal);
        Limits = limits ?? SandboxLimits.Default;
        MaxOutputBytes = maxOutputBytes;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public SandboxImage Image { get; }

    public IReadOnlyDictionary<string, string> Environment { get; }

    public SandboxLimits Limits { get; }

    public int MaxOutputBytes { get; }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentNamePattern();
}

/// <summary>One command executed inside an existing sandbox.</summary>
public sealed record SandboxExecutionRequest
{
    public SandboxExecutionRequest(
        IReadOnlyList<string> command,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Count == 0 || command.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException(
                "A sandbox execution requires a non-empty command.",
                nameof(command));
        }

        if (timeout is { } limit && (limit <= TimeSpan.Zero || limit > TimeSpan.FromHours(1)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                "The execution timeout must be between zero and one hour.");
        }

        Command = command.ToArray();
        Timeout = timeout;
    }

    public IReadOnlyList<string> Command { get; }

    public TimeSpan? Timeout { get; }
}

/// <summary>Bounded, explicit outcome of a sandbox execution.</summary>
public sealed record SandboxExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    bool OutputTruncated,
    TimeSpan Duration);

/// <summary>
/// A live engagement-scoped sandbox. Disposing the handle stops containers and removes the
/// engagement network; callers must not receive a host or local-process execution path.
/// </summary>
public interface ISandboxHandle : IAsyncDisposable
{
    Guid EngagementId { get; }

    string NetworkName { get; }

    bool IsStopped { get; }

    Task<SandboxExecutionResult> ExecuteAsync(
        SandboxExecutionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Stops running workloads and detaches the engagement network.</summary>
    Task StopAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The only permitted way to launch isolated assessment workloads. Implementations must
/// enforce least privilege and fail closed when the runtime or configuration is unavailable.
/// </summary>
public interface ISandboxRunner
{
    Task<ISandboxHandle> CreateAsync(
        SandboxSpec spec,
        CancellationToken cancellationToken = default);
}

/// <summary>An explicit, non-permissive sandbox failure suitable for audit and logs.</summary>
public sealed class SandboxException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>How governed tool execution is wired. Disabled is the fail-closed default.</summary>
public enum SandboxMode
{
    Disabled = 0,
    Docker = 1,
    Mcp = 2
}

/// <summary>
/// Runtime composition for the tool sandbox. Values are validated where they are consumed so
/// an invalid or missing configuration fails closed instead of silently degrading.
/// </summary>
public sealed record SandboxExecutionOptions
{
    public SandboxMode Mode { get; init; } = SandboxMode.Disabled;

    public string CatalogPath { get; init; } = "deploy/tools/catalog.json";

    public SandboxLimits Limits { get; init; } = SandboxLimits.Default;

    /// <summary>Host address the per-engagement egress proxy listens on.</summary>
    public string ProxyBindAddress { get; init; } = "127.0.0.1";

    /// <summary>Name containers use to reach the host-side egress proxy.</summary>
    public string ContainerProxyHost { get; init; } = "host.docker.internal";

    /// <summary>Optional tool-name to catalog-entry-name overrides.</summary>
    public IReadOnlyDictionary<string, string> ToolImageOverrides { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public SandboxExecutionOptions EnsureValid()
    {
        if (!Enum.IsDefined(Mode))
        {
            throw new ArgumentException("Unknown sandbox mode.", nameof(Mode));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(CatalogPath, nameof(CatalogPath));
        ArgumentException.ThrowIfNullOrWhiteSpace(ProxyBindAddress, nameof(ProxyBindAddress));
        ArgumentException.ThrowIfNullOrWhiteSpace(ContainerProxyHost, nameof(ContainerProxyHost));
        ArgumentNullException.ThrowIfNull(Limits, nameof(Limits));
        return this;
    }
}