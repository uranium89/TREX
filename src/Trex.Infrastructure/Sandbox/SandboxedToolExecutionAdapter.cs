using System.Text.Json;

using Trex.Application.Sandbox;
using Trex.Application.Tools;
using Trex.Domain.Tools;

namespace Trex.Infrastructure.Sandbox;

/// <summary>
/// Governed container sandbox adapter. It resolves a digest-pinned image from the validated
/// tool catalog, starts an engagement-bound egress proxy, and runs the tool inside the Docker
/// sandbox with proxy-only egress. Anything missing or invalid fails closed.
/// </summary>
public sealed class SandboxedToolExecutionAdapter : IToolExecutionSandbox
{
    private readonly ISandboxRunner _runner;
    private readonly EgressProxyLeaseManager _leases;
    private readonly SandboxExecutionOptions _options;

    public SandboxedToolExecutionAdapter(
        ISandboxRunner runner,
        EgressProxyLeaseManager leases,
        SandboxExecutionOptions options)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _leases = leases ?? throw new ArgumentNullException(nameof(leases));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).EnsureValid();
    }

    /// <summary>
    /// Legacy context-free entry point. Running without engagement context would bypass proxy
    /// binding, so it is rejected instead of silently degrading.
    /// </summary>
    public Task<ToolExecutionResult> ExecuteAsync(
        ToolDefinition tool,
        JsonElement arguments,
        CancellationToken cancellationToken = default) =>
        throw new SandboxException(
            "Sandboxed tool execution requires tenant, engagement, and target context.");

    public async Task<ToolExecutionResult> ExecuteAsync(
        ToolDefinition tool,
        JsonElement arguments,
        ToolExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(context);

        if (_options.Mode != SandboxMode.Docker)
        {
            throw new SandboxException(
                "The container sandbox adapter requires Sandbox:Mode=Docker.");
        }

        JsonSchemaValidator.ValidateArguments(tool.ParametersSchema, arguments);
        var image = ToolCatalogValidator.ResolveImage(
            _options.CatalogPath, tool.RemoteName, _options.ToolImageOverrides);

        await using var lease = _leases.Acquire(
            context.TenantId, context.EngagementId, context.CorrelationId, cancellationToken);

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HTTP_PROXY"] = lease.ProxyUrl,
            ["HTTPS_PROXY"] = lease.ProxyUrl,
            ["ALL_PROXY"] = lease.ProxyUrl,
            ["NO_PROXY"] = string.Empty
        };

        var spec = new SandboxSpec(
            context.TenantId,
            context.EngagementId,
            image,
            environment,
            _options.Limits);

        await using var handle = await _runner
            .CreateAsync(spec, cancellationToken)
            .ConfigureAwait(false);

        var execution = await handle
            .ExecuteAsync(
                new SandboxExecutionRequest(
                    BuildCommand(tool, arguments),
                    _options.Limits.WallClock),
                cancellationToken)
            .ConfigureAwait(false);

        var output = string.IsNullOrWhiteSpace(execution.StandardError)
            ? execution.StandardOutput
            : string.Concat(
                execution.StandardOutput,
                Environment.NewLine,
                execution.StandardError);

        return new ToolExecutionResult(
            execution.ExitCode != 0 || execution.TimedOut,
            output,
            []);
    }

    /// <summary>
    /// Fixed argument vector: the registered remote tool name plus the schema-validated JSON
    /// payload as one argv element. Nothing is ever interpolated into a host shell.
    /// </summary>
    private static IReadOnlyList<string> BuildCommand(
        ToolDefinition tool,
        JsonElement arguments) =>
        [tool.RemoteName, "--arguments", arguments.GetRawText()];
}