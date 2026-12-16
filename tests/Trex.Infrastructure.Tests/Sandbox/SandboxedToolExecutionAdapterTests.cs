using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Trex.Application.Sandbox;
using Trex.Application.Tools;
using Trex.Domain.Governance;
using Trex.Domain.Tools;
using Trex.Infrastructure.Sandbox;

namespace Trex.Infrastructure.Tests.Sandbox;

public sealed class SandboxedToolExecutionAdapterTests
{
    private const string Digest =
        "sha256:73aaf090f3d85aa34ee199857f03fa3a95c8ede2ffd4cc2cdb5b94e566b11662";

    private static readonly Guid EngagementId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly JsonElement Arguments = JsonDocument
        .Parse("""{"host":"target.test","port":8080}""")
        .RootElement.Clone();

    [Fact]
    public async Task Disabled_mode_fails_closed()
    {
        using var catalog = new CatalogFixture();
        var runner = new RecordingSandboxRunner(EngagementId);
        var adapter = CreateAdapter(runner, catalog.Path, SandboxMode.Disabled);

        var exception = await Assert.ThrowsAsync<SandboxException>(
            () => adapter.ExecuteAsync(CreateTool(), Arguments, CreateContext()));

        Assert.Contains("Sandbox:Mode=Docker", exception.Message, StringComparison.Ordinal);
        Assert.Null(runner.Spec);
    }

    [Fact]
    public async Task Context_free_execution_is_rejected_instead_of_bypassing_the_proxy()
    {
        using var catalog = new CatalogFixture();
        var runner = new RecordingSandboxRunner(EngagementId);
        var adapter = CreateAdapter(runner, catalog.Path, SandboxMode.Docker);

        await Assert.ThrowsAsync<SandboxException>(
            () => adapter.ExecuteAsync(CreateTool(), Arguments));
        Assert.Null(runner.Spec);
    }

    [Fact]
    public async Task Invalid_catalog_fails_closed()
    {
        var runner = new RecordingSandboxRunner(EngagementId);
        var adapter = CreateAdapter(runner, "/nonexistent/catalog.json", SandboxMode.Docker);

        var exception = await Assert.ThrowsAsync<SandboxException>(
            () => adapter.ExecuteAsync(CreateTool(), Arguments, CreateContext()));

        Assert.Contains("catalog", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(runner.Spec);
    }

    [Fact]
    public async Task Unregistered_tool_fails_closed()
    {
        using var catalog = new CatalogFixture(name: "other-tool");
        var runner = new RecordingSandboxRunner(EngagementId);
        var adapter = CreateAdapter(runner, catalog.Path, SandboxMode.Docker);

        await Assert.ThrowsAsync<SandboxException>(
            () => adapter.ExecuteAsync(CreateTool(), Arguments, CreateContext()));
        Assert.Null(runner.Spec);
    }

    [Fact]
    public async Task Pinned_image_proxy_environment_and_fixed_command_are_used()
    {
        using var catalog = new CatalogFixture(name: "web");
        var runner = new RecordingSandboxRunner(EngagementId)
        {
            Handle =
            {
                Result = new SandboxExecutionResult(
                    0, """{"ok":true}""", string.Empty, false, false, TimeSpan.FromSeconds(1))
            }
        };
        var authorizer = new StubAuthorizer { Allow = true };
        var adapter = CreateAdapter(runner, catalog.Path, SandboxMode.Docker, authorizer);
        var context = CreateContext();

        var result = await adapter.ExecuteAsync(CreateTool(), Arguments, context);

        Assert.False(result.IsError);
        Assert.Equal("""{"ok":true}""", result.Output);
        Assert.NotNull(runner.Spec);
        Assert.Equal($"busybox@{Digest}", runner.Spec.Image.Reference);
        Assert.Equal(context.TenantId, runner.Spec.TenantId);
        Assert.Equal(context.EngagementId, runner.Spec.EngagementId);
        Assert.True(
            runner.Spec.Environment["HTTP_PROXY"].StartsWith(
                "http://lease:", StringComparison.Ordinal)
            && runner.Spec.Environment["HTTP_PROXY"].Contains(
                "@host.docker.internal:", StringComparison.Ordinal),
            runner.Spec.Environment["HTTP_PROXY"]);
        Assert.Equal(runner.Spec.Environment["HTTP_PROXY"], runner.Spec.Environment["HTTPS_PROXY"]);
        Assert.Equal(runner.Spec.Environment["HTTP_PROXY"], runner.Spec.Environment["ALL_PROXY"]);
        Assert.Equal(string.Empty, runner.Spec.Environment["NO_PROXY"]);
        Assert.Equal(
            ["web.http_inspect", "--arguments", Arguments.GetRawText()],
            runner.Handle.Request!.Command);
        Assert.True(runner.Handle.Disposed);
    }

    [Fact]
    public async Task Cancellation_is_propagated_to_the_runner()
    {
        using var catalog = new CatalogFixture();
        var runner = new RecordingSandboxRunner(EngagementId);
        var adapter = CreateAdapter(runner, catalog.Path, SandboxMode.Docker);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => adapter.ExecuteAsync(
                CreateTool(), Arguments, CreateContext(), cancellation.Token));
        Assert.Null(runner.Spec);
    }

    [Fact]
    public async Task Out_of_scope_request_through_the_lease_proxy_is_denied_and_authorized()
    {
        using var catalog = new CatalogFixture();
        var authorizer = new StubAuthorizer { Allow = false };
        var leases = new EgressProxyLeaseManager(
            authorizer,
            new SandboxExecutionOptions
            {
                Mode = SandboxMode.Docker,
                CatalogPath = catalog.Path,
                ProxyBindAddress = "127.0.0.1"
            });

        await using var lease = leases.Acquire("tenant-a", EngagementId, "corr-deny");
        var proxy = new Uri(lease.ProxyUrl);
        var credential = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"lease:{proxy.UserInfo.Split(':')[1]}"));

        // Without the per-lease credential the proxy refuses the client outright.
        using (var unauthenticated = new TcpClient())
        {
            await unauthenticated.ConnectAsync(
                lease.Server.Endpoint!.Address, lease.Server.Endpoint.Port);
            var unauthenticatedStream = unauthenticated.GetStream();
            await unauthenticatedStream.WriteAsync(
                Encoding.ASCII.GetBytes(
                    "GET http://blocked.test/ HTTP/1.1\r\nHost: blocked.test\r\n\r\n"));
            using var unauthenticatedReader =
                new StreamReader(unauthenticatedStream, Encoding.ASCII, leaveOpen: true);
            var unauthenticatedResponse = await unauthenticatedReader.ReadToEndAsync();
            Assert.Contains("407", unauthenticatedResponse, StringComparison.Ordinal);
            Assert.Empty(authorizer.Calls);
        }

        using var client = new TcpClient();
        await client.ConnectAsync(lease.Server.Endpoint!.Address, lease.Server.Endpoint.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes(
                "GET http://blocked.test/ HTTP/1.1\r\nHost: blocked.test\r\n"
                + $"Proxy-Authorization: Basic {credential}\r\n\r\n"));
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var response = await reader.ReadToEndAsync();

        Assert.Contains("403", response, StringComparison.Ordinal);
        Assert.Contains(("blocked.test", 80), authorizer.Calls);
    }

    private static SandboxedToolExecutionAdapter CreateAdapter(
        ISandboxRunner runner,
        string catalogPath,
        SandboxMode mode,
        IEgressAuthorizer? authorizer = null)
    {
        var options = new SandboxExecutionOptions
        {
            Mode = mode,
            CatalogPath = catalogPath,
            ProxyBindAddress = "127.0.0.1"
        };
        var leases = new EgressProxyLeaseManager(authorizer ?? new StubAuthorizer(), options);
        return new SandboxedToolExecutionAdapter(runner, leases, options);
    }

    private static ToolExecutionContext CreateContext() =>
        new("tenant-a", EngagementId, "corr-1", "target.test", 8080);

    private static ToolDefinition CreateTool() => ToolDefinition.Create(
        "tenant-a",
        "web.http_inspect",
        1,
        "Inspect a web target.",
        ActionClass.Passive,
        JsonDocument
            .Parse("""
                {
                  "type": "object",
                  "properties": { "host": { "type": "string" }, "port": { "type": "integer" } },
                  "required": ["host", "port"],
                  "additionalProperties": false
                }
                """)
            .RootElement.Clone(),
        Guid.NewGuid(),
        "web.http_inspect",
        "host",
        "port",
        isEnabled: true,
        "security-reviewer",
        DateTimeOffset.UtcNow);

    private sealed class RecordingSandboxRunner(Guid engagementId) : ISandboxRunner
    {
        public SandboxSpec? Spec { get; private set; }

        public RecordingSandboxHandle Handle { get; } = new(engagementId);

        public Task<ISandboxHandle> CreateAsync(
            SandboxSpec spec,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Spec = spec;
            return Task.FromResult<ISandboxHandle>(Handle);
        }
    }

    private sealed class RecordingSandboxHandle(Guid engagementId) : ISandboxHandle
    {
        public Guid EngagementId { get; } = engagementId;

        public string NetworkName => "trex-net-test";

        public bool IsStopped { get; private set; }

        public bool Disposed { get; private set; }

        public SandboxExecutionRequest? Request { get; private set; }

        public SandboxExecutionResult Result { get; set; } =
            new(0, string.Empty, string.Empty, false, false, TimeSpan.Zero);

        public Task<SandboxExecutionResult> ExecuteAsync(
            SandboxExecutionRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            return Task.FromResult(Result);
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            IsStopped = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            IsStopped = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubAuthorizer : IEgressAuthorizer
    {
        public bool Allow { get; init; }

        public List<(string Host, int Port)> Calls { get; } = [];

        public Task<EgressAuthorization> AuthorizeAsync(
            string tenantId,
            Guid engagementId,
            string host,
            int port,
            string correlationId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((host, port));
            return Task.FromResult(
                Allow
                    ? EgressAuthorization.Allow(
                        "scope", host, port, [IPAddress.Loopback], "test allow", "roe:test")
                    : EgressAuthorization.Deny("scope", host, port, "test deny"));
        }
    }

    private sealed class CatalogFixture : IDisposable
    {
        private const string Sbom =
            """{"bomFormat":"CycloneDX","specVersion":"1.5","components":[{"type":"library","name":"webscanner"}]}""";

        private const string Scan =
            """{"scanner":"trivy","version":"0.58.0","summary":{"critical":0,"high":0,"medium":1}}""";

        public CatalogFixture(string name = "web")
        {
            Directory = System.IO.Directory.CreateTempSubdirectory("trex-sandbox-catalog-").FullName;
            File.WriteAllText(System.IO.Path.Combine(Directory, "sbom.json"), Sbom);
            File.WriteAllText(System.IO.Path.Combine(Directory, "scan.json"), Scan);
            Path = System.IO.Path.Combine(Directory, "catalog.json");
            File.WriteAllText(Path, Catalog(name));
        }

        public string Directory { get; }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of a temp fixture.
            }
        }

        private static string Catalog(string name) => $$"""
            {
              "schemaVersion": 1,
              "images": [
                {
                  "name": "{{name}}",
                  "reference": "busybox@{{Digest}}",
                  "purpose": "Pinned fixture image.",
                  "sbom": { "path": "sbom.json", "sha256": "{{Hash(Sbom)}}" },
                  "scan": {
                    "path": "scan.json",
                    "sha256": "{{Hash(Scan)}}",
                    "critical": 0,
                    "high": 0,
                    "scannedAtUtc": "2026-12-14T00:00:00Z"
                  },
                  "review": {
                    "approvedBy": "security-reviewer",
                    "approvedAtUtc": "2026-12-14T00:00:00Z",
                    "changeReference": "M15 fixture"
                  }
                }
              ]
            }
            """;

        private static string Hash(string value) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}