using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Trex.Application.Sandbox;

namespace Trex.Infrastructure.Sandbox;

/// <summary>
/// Docker-backed sandbox runner. Each engagement gets a dedicated bridge network; every
/// execution runs in a fresh container with a non-root user, read-only root filesystem,
/// dropped capabilities, and CPU/memory/PID/wall-clock limits. There is no host-process
/// execution path.
/// </summary>
public sealed class DockerSandboxRunner(DockerSandboxOptions? options = null) : ISandboxRunner
{
    private readonly DockerSandboxOptions _options =
        (options ?? new DockerSandboxOptions()).Validate();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _locks =
        new(StringComparer.Ordinal);

    public async Task<ISandboxHandle> CreateAsync(
        SandboxSpec spec,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var networkName = BuildNetworkName(spec);
        var gate = _locks.GetOrAdd(networkName, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureNetworkAsync(networkName, spec, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }

        return new DockerSandboxHandle(this, spec, networkName);
    }

    internal string BuildNetworkName(SandboxSpec spec)
    {
        var material = Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{spec.TenantId}|{spec.EngagementId:D}"));
        var hash = Convert.ToHexStringLower(SHA256.HashData(material));
        return $"{_options.NetworkPrefix}-{hash[..24]}";
    }

    internal async Task StopContainersAsync(
        Guid engagementId,
        CancellationToken cancellationToken)
    {
        var list = await RunDockerAsync(
            DockerSandboxCommandBuilder.BuildListContainersForEngagement(engagementId),
            cancellationToken).ConfigureAwait(false);

        if (list.ExitCode != 0)
        {
            return;
        }

        foreach (var container in list.StandardOutput.Split(
            '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _ = await RunDockerAsync(
                DockerSandboxCommandBuilder.BuildRemoveContainer(container),
                cancellationToken).ConfigureAwait(false);
        }
    }

    internal async Task RemoveNetworkAsync(string networkName, CancellationToken cancellationToken)
    {
        _ = await RunDockerAsync(
            DockerSandboxCommandBuilder.BuildNetworkRemove(networkName),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<DockerCommandResult> RunDockerAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _options.DockerExecutable,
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
        try
        {
            if (!process.Start())
            {
                throw new SandboxException("The Docker CLI did not start.");
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new SandboxException(
                $"The Docker CLI '{_options.DockerExecutable}' is unavailable.", exception);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.CommandTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new SandboxException("A Docker control command timed out.");
        }

        return new DockerCommandResult(
            process.ExitCode,
            await stdout.ConfigureAwait(false),
            await stderr.ConfigureAwait(false));
    }

    private async Task EnsureNetworkAsync(
        string networkName,
        SandboxSpec spec,
        CancellationToken cancellationToken)
    {
        var inspect = await RunDockerAsync(
            DockerSandboxCommandBuilder.BuildNetworkInspect(networkName),
            cancellationToken).ConfigureAwait(false);
        if (inspect.ExitCode == 0)
        {
            return;
        }

        var create = await RunDockerAsync(
            DockerSandboxCommandBuilder.BuildNetworkCreate(
                networkName, spec, _options.UseInternalNetwork),
            cancellationToken).ConfigureAwait(false);
        if (create.ExitCode != 0
            && !create.StandardError.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            throw new SandboxException(
                $"Could not create the engagement network: {Shorten(create.StandardError)}");
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process already exited between the check and the kill.
        }
    }

    internal static string Shorten(string value)
    {
        const int maximum = 512;
        var trimmed = value.Trim();
        return trimmed.Length <= maximum ? trimmed : string.Concat(trimmed.AsSpan(0, maximum), "...");
    }

    internal sealed record DockerCommandResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class DockerSandboxHandle : ISandboxHandle
    {
        private readonly DockerSandboxRunner _runner;
        private readonly SandboxSpec _spec;
        private readonly string _networkName;
        private readonly object _sync = new();
        private bool _stopped;

        public DockerSandboxHandle(
            DockerSandboxRunner runner,
            SandboxSpec spec,
            string networkName)
        {
            _runner = runner;
            _spec = spec;
            _networkName = networkName;
        }

        public Guid EngagementId => _spec.EngagementId;

        public string NetworkName => _networkName;

        public bool IsStopped
        {
            get
            {
                lock (_sync)
                {
                    return _stopped;
                }
            }
        }

        public async Task<SandboxExecutionResult> ExecuteAsync(
            SandboxExecutionRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ObjectDisposedException.ThrowIf(IsStopped, this);

            var containerName = $"trex-run-{Guid.NewGuid():N}";
            var arguments = DockerSandboxCommandBuilder.BuildRun(
                containerName, _networkName, _spec, request, _runner._options);

            var stopwatch = Stopwatch.StartNew();
            var startInfo = new ProcessStartInfo
            {
                FileName = _runner._options.DockerExecutable,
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
            try
            {
                if (!process.Start())
                {
                    throw new SandboxException("The sandbox container did not start.");
                }
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                throw new SandboxException(
                    $"The Docker CLI '{_runner._options.DockerExecutable}' is unavailable.", exception);
            }

            var stdout = ReadBoundedAsync(process.StandardOutput, _spec.MaxOutputBytes);
            var stderr = ReadBoundedAsync(process.StandardError, _spec.MaxOutputBytes);
            var timedOut = false;

            var timeout = request.Timeout ?? _spec.Limits.WallClock;
            using var deadline = new CancellationTokenSource(timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, deadline.Token);
            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Kill the attached `docker run` CLI first. Otherwise a forced container
                // removal can block behind the live client and turn a 1s timeout into 30s+.
                TryKill(process);
                await _runner.RunDockerAsync(
                    DockerSandboxCommandBuilder.BuildRemoveContainer(containerName),
                    CancellationToken.None).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                timedOut = true;
            }

            var output = await stdout.ConfigureAwait(false);
            var error = await stderr.ConfigureAwait(false);
            stopwatch.Stop();

            if (timedOut)
            {
                return new SandboxExecutionResult(
                    -1, output.Text, error.Text, true, output.Truncated || error.Truncated, stopwatch.Elapsed);
            }

            if (process.ExitCode == 125)
            {
                throw new SandboxException(
                    $"The sandbox container failed to run: {Shorten(error.Text)}");
            }

            return new SandboxExecutionResult(
                process.ExitCode,
                output.Text,
                error.Text,
                false,
                output.Truncated || error.Truncated,
                stopwatch.Elapsed);
        }

        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            if (IsStopped)
            {
                return;
            }

            await _runner.StopContainersAsync(_spec.EngagementId, cancellationToken)
                .ConfigureAwait(false);
            await _runner.RemoveNetworkAsync(_networkName, cancellationToken).ConfigureAwait(false);

            lock (_sync)
            {
                _stopped = true;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }

        private static async Task<BoundedOutput> ReadBoundedAsync(
            StreamReader reader,
            int maximumCharacters)
        {
            var builder = new StringBuilder(Math.Min(maximumCharacters, 16 * 1024));
            var buffer = new char[4096];
            var truncated = false;

            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var remaining = maximumCharacters - builder.Length;
                if (remaining <= 0)
                {
                    truncated = true;
                    continue;
                }

                var take = Math.Min(read, remaining);
                builder.Append(buffer, 0, take);
                if (take < read)
                {
                    truncated = true;
                }
            }

            return new BoundedOutput(builder.ToString(), truncated);
        }

        private sealed record BoundedOutput(string Text, bool Truncated);
    }
}