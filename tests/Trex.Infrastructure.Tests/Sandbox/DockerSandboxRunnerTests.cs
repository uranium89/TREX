using System.Diagnostics;

using Trex.Application.Sandbox;
using Trex.Infrastructure.Sandbox;

namespace Trex.Infrastructure.Tests.Sandbox;

/// <summary>
/// These tests exercise the real Docker runtime with a pinned, tiny control image. They use
/// no external target and create only loopback/management traffic. If Docker is unavailable
/// the tests fail explicitly: a silent local-process fallback would violate the sandbox
/// contract.
/// </summary>
public sealed class DockerSandboxRunnerTests
{
    private const string Repository = "busybox";
    private const string Digest =
        "sha256:73aaf090f3d85aa34ee199857f03fa3a95c8ede2ffd4cc2cdb5b94e566b11662";

    private static readonly SandboxImage Image = SandboxImage.Create(Repository, Digest);
    private static readonly SemaphoreSlim PrepareGate = new(1, 1);
    private static bool _prepared;

    [Fact]
    public async Task Executes_a_bounded_command_in_an_isolated_network()
    {
        await PrepareAsync();
        var spec = NewSpec(maxOutputBytes: 8192);

        await using var handle = await new DockerSandboxRunner().CreateAsync(spec);
        var result = await handle.ExecuteAsync(
            new SandboxExecutionRequest(["sh", "-c", "printf 'sandbox-ok'"]));

        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("sandbox-ok", result.StandardOutput);
        Assert.False(result.OutputTruncated);

        var network = await DockerAsync("network", "inspect", handle.NetworkName);
        Assert.Equal(0, network.ExitCode);
        Assert.Contains(spec.EngagementId.ToString("D"), network.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Returns_nonzero_exit_codes_without_leaking_host_state()
    {
        await PrepareAsync();
        await using var handle = await new DockerSandboxRunner().CreateAsync(NewSpec());

        var result = await handle.ExecuteAsync(
            new SandboxExecutionRequest(["sh", "-c", "echo failure >&2; exit 7"]));

        Assert.Equal(7, result.ExitCode);
        Assert.Contains("failure", result.StandardError, StringComparison.Ordinal);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task Output_is_truncated_at_the_configured_limit()
    {
        await PrepareAsync();
        await using var handle = await new DockerSandboxRunner().CreateAsync(
            NewSpec(maxOutputBytes: 1024));

        var result = await handle.ExecuteAsync(
            new SandboxExecutionRequest(["sh", "-c", "yes a | head -c 20000"]));

        Assert.True(result.OutputTruncated);
        Assert.Equal(1024, result.StandardOutput.Length);
    }

    [Fact]
    public async Task A_wall_clock_timeout_kills_the_container_and_is_reported()
    {
        await PrepareAsync();
        await using var handle = await new DockerSandboxRunner().CreateAsync(NewSpec());
        var stopwatch = Stopwatch.StartNew();

        var result = await handle.ExecuteAsync(
            new SandboxExecutionRequest(["sleep", "30"], TimeSpan.FromSeconds(1)));

        stopwatch.Stop();
        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20), stopwatch.Elapsed.ToString());
        await Task.Delay(200);
        Assert.Empty(await ContainersForAsync(handle.EngagementId));
    }

    [Fact]
    public async Task Cancellation_stops_execution_and_cleans_up()
    {
        await PrepareAsync();
        await using var handle = await new DockerSandboxRunner().CreateAsync(NewSpec());
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handle.ExecuteAsync(
                new SandboxExecutionRequest(["sleep", "30"], TimeSpan.FromSeconds(30)),
                cancellation.Token));

        await Task.Delay(200);
        Assert.Empty(await ContainersForAsync(handle.EngagementId));
    }

    [Fact]
    public async Task Networks_are_per_engagement_and_removed_on_stop()
    {
        await PrepareAsync();
        var first = await new DockerSandboxRunner().CreateAsync(NewSpec());
        var second = await new DockerSandboxRunner().CreateAsync(NewSpec());

        Assert.NotEqual(first.NetworkName, second.NetworkName);
        Assert.Equal(0, (await DockerAsync("network", "inspect", first.NetworkName)).ExitCode);
        Assert.Equal(0, (await DockerAsync("network", "inspect", second.NetworkName)).ExitCode);

        await first.StopAsync();
        Assert.True(first.IsStopped);
        Assert.NotEqual(0, (await DockerAsync("network", "inspect", first.NetworkName)).ExitCode);
        Assert.Equal(0, (await DockerAsync("network", "inspect", second.NetworkName)).ExitCode);

        await second.DisposeAsync();
        Assert.NotEqual(0, (await DockerAsync("network", "inspect", second.NetworkName)).ExitCode);
    }

    [Fact]
    public async Task Engagement_network_has_no_direct_egress_route()
    {
        await PrepareAsync();
        await using var handle = await new DockerSandboxRunner().CreateAsync(NewSpec());

        var inspect = await DockerAsync(
            "network", "inspect", handle.NetworkName, "--format", "{{.Internal}}");

        Assert.Equal(0, inspect.ExitCode);
        Assert.Equal("true", inspect.StandardOutput.Trim());
    }

    [Fact]
    public async Task Execute_after_stop_is_explicitly_rejected()
    {
        await PrepareAsync();
        var handle = await new DockerSandboxRunner().CreateAsync(NewSpec());
        await handle.StopAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => handle.ExecuteAsync(new SandboxExecutionRequest(["true"])));
        await handle.DisposeAsync();
    }

    [Fact]
    public async Task Unknown_image_digest_fails_closed()
    {
        await PrepareAsync();
        var missing = SandboxImage.Create(Repository, "sha256:" + new string('0', 64));
        await using var handle = await new DockerSandboxRunner().CreateAsync(
            new SandboxSpec("tenant-a", Guid.NewGuid(), missing));

        await Assert.ThrowsAsync<SandboxException>(
            () => handle.ExecuteAsync(new SandboxExecutionRequest(["true"])));
    }

    [Fact]
    public async Task Unavailable_runtime_fails_closed()
    {
        var runner = new DockerSandboxRunner(
            new DockerSandboxOptions { DockerExecutable = "trex-docker-not-installed" });

        await Assert.ThrowsAsync<SandboxException>(
            () => runner.CreateAsync(NewSpec()));
    }

    private static SandboxSpec NewSpec(int maxOutputBytes = 8192) => new(
        "tenant-sandbox-tests",
        Guid.NewGuid(),
        Image,
        new Dictionary<string, string> { ["TREX_TEST"] = "1" },
        new SandboxLimits(500, 128L * 1024 * 1024, 64, TimeSpan.FromSeconds(30)),
        maxOutputBytes);

    private static async Task PrepareAsync()
    {
        await PrepareGate.WaitAsync();
        try
        {
            if (_prepared)
            {
                return;
            }

            var info = await DockerAsync("info");
            Assert.True(info.ExitCode == 0, $"Docker is required for sandbox tests: {info.StandardError}");

            var inspect = await DockerAsync("image", "inspect", $"{Repository}@{Digest}");
            if (inspect.ExitCode != 0)
            {
                var pull = await DockerAsync("pull", $"{Repository}@{Digest}");
                Assert.True(pull.ExitCode == 0, $"Could not pull the pinned fixture image: {pull.StandardError}");
            }

            _prepared = true;
        }
        finally
        {
            PrepareGate.Release();
        }
    }

    private static async Task<List<string>> ContainersForAsync(Guid engagementId)
    {
        var result = await DockerAsync(
            "ps", "--quiet",
            "--filter", $"label={DockerSandboxCommandBuilder.ManagedLabel}=true",
            "--filter", $"label={DockerSandboxCommandBuilder.EngagementLabel}={engagementId:D}");

        Assert.Equal(0, result.ExitCode);
        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> DockerAsync(
        params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "docker",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout, await stderr);
    }
}