using System.Globalization;
using System.Text.RegularExpressions;

using Trex.Application.Sandbox;

namespace Trex.Infrastructure.Sandbox;

/// <summary>
/// Pure construction of Docker CLI argument lists. Keeping this separate makes the
/// least-privilege configuration independently reviewable and testable.
/// </summary>
public static partial class DockerSandboxCommandBuilder
{
    public const string ManagedLabel = "trex.runner.managed";
    public const string EngagementLabel = "trex.runner.engagement_id";
    public const string TenantLabel = "trex.runner.tenant";

    public static IReadOnlyList<string> BuildNetworkInspect(string networkName)
    {
        ValidateName(networkName, nameof(networkName));
        return ["network", "inspect", networkName];
    }

    public static IReadOnlyList<string> BuildNetworkCreate(
        string networkName,
        SandboxSpec spec,
        bool internalNetwork = true)
    {
        ValidateName(networkName, nameof(networkName));
        ArgumentNullException.ThrowIfNull(spec);

        var arguments = new List<string>
        {
            "network", "create",
            "--driver", "bridge"
        };
        if (internalNetwork)
        {
            // No default route or NAT: the proxy must be attached to this network.
            arguments.Add("--internal");
        }

        arguments.AddRange(
        [
            "--label", $"{ManagedLabel}=true",
            "--label", $"{EngagementLabel}={spec.EngagementId:D}",
            "--label", $"{TenantLabel}={spec.TenantId}",
            networkName
        ]);
        return arguments;
    }

    public static IReadOnlyList<string> BuildNetworkRemove(string networkName)
    {
        ValidateName(networkName, nameof(networkName));
        return ["network", "rm", networkName];
    }

    public static IReadOnlyList<string> BuildListContainersForEngagement(Guid engagementId) =>
    [
        "ps", "--quiet",
        "--filter", $"label={ManagedLabel}=true",
        "--filter", $"label={EngagementLabel}={engagementId:D}"
    ];

    public static IReadOnlyList<string> BuildRemoveContainer(string containerName)
    {
        ValidateName(containerName, nameof(containerName));
        return ["rm", "--force", containerName];
    }

    public static IReadOnlyList<string> BuildRun(
        string containerName,
        string networkName,
        SandboxSpec spec,
        SandboxExecutionRequest request,
        DockerSandboxOptions options)
    {
        ValidateName(containerName, nameof(containerName));
        ValidateName(networkName, nameof(networkName));
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        var arguments = new List<string>
        {
            "run",
            "--rm",
            "--name", containerName,
            "--network", networkName,
            "--user", options.NonRootUser,
            "--cap-drop", "ALL",
            "--security-opt", "no-new-privileges",
            // Sandbox output is streamed to the runner; the Docker log must not be able to
            // fill the host disk when a tool floods stdout.
            "--log-driver", "none",
            "--pids-limit", spec.Limits.PidLimit.ToString(CultureInfo.InvariantCulture),
            "--memory", spec.Limits.MemoryBytes.ToString(CultureInfo.InvariantCulture),
            "--memory-swap", spec.Limits.MemoryBytes.ToString(CultureInfo.InvariantCulture),
            "--cpus", (spec.Limits.CpuMilliCores / 1000.0).ToString("0.###", CultureInfo.InvariantCulture),
            "--ulimit", "nofile=1024:1024",
            "--label", $"{ManagedLabel}=true",
            "--label", $"{EngagementLabel}={spec.EngagementId:D}",
            "--label", $"{TenantLabel}={spec.TenantId}"
        };

        if (options.UseReadOnlyRootFilesystem)
        {
            arguments.Add("--read-only");
            arguments.Add("--tmpfs");
            arguments.Add($"/tmp:rw,noexec,nosuid,size={options.TemporaryFileSystemSize}");
        }

        // The engagement network is internal (no default route). When a proxy is injected the
        // container may only reach the host-side proxy through the explicit host gateway.
        if (spec.Environment.Keys.Any(key =>
                string.Equals(key, "HTTP_PROXY", StringComparison.Ordinal)
                || string.Equals(key, "HTTPS_PROXY", StringComparison.Ordinal)))
        {
            arguments.Add("--add-host");
            arguments.Add($"{options.HostGatewayAlias}:host-gateway");
        }

        foreach (var (key, value) in spec.Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            arguments.Add("--env");
            arguments.Add($"{key}={value}");
        }

        arguments.Add(spec.Image.Reference);
        arguments.AddRange(request.Command);
        return arguments;
    }

    private static void ValidateName(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (!SafeNamePattern().IsMatch(value))
        {
            throw new ArgumentException(
                "Docker resource names must be lower-case alphanumeric with dashes.",
                parameterName);
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeNamePattern();
}