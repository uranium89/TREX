using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Trex.Application.Governance.Contracts;
using Trex.Application.Llm;
using Trex.Application.Llm.Testing;
using Trex.Application.Sandbox;
using Trex.Application.Tools;
using Trex.Domain.Engagements;
using Trex.Domain.Tools;
using Trex.Infrastructure.Sandbox;
using Trex.WebScanner;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class UrlWebAssessmentEndToEndTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions ScannerJsonOptions =
        new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Url_staging_independent_approval_scan_findings_and_stop()
    {
        await using var website = new LoopbackWebsite();
        var probe = new ScanProbeState();
        using var custom = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddTrexEgressAuthorization();
                services.RemoveAll<IToolExecutionSandbox>();
                services.AddScoped<IToolExecutionSandbox, LocalScannerSandbox>();
                services.AddSingleton(probe);
                services.RemoveAll<IChatClientProvider>();
                services.AddSingleton<IChatClientProvider>(
                    new FixedChatClientProvider(
                        new DeterministicMockChatClient(
                        [
                            MockResponse.TextResponse(PlannerResponse(website.Port)),
                            MockResponse.TextResponse(WorkerResponse)
                        ])));
                services.RemoveAll<LlmGatewayOptions>();
                services.AddSingleton(new LlmGatewayOptions
                {
                    Profiles = new Dictionary<string, LlmProfile>
                    {
                        ["default"] = new("default", ["mock"])
                    },
                    DefaultProfile = "default"
                });
            });
        });

        var tenant = $"tenant-{Guid.NewGuid():N}";
        var creator = Client(custom, "operator-1", tenant);
        var reviewer = Client(custom, "reviewer-1", tenant);

        await PostAsync<JsonElement>(creator, "/api/system/tools/seed-web-defaults", new { });
        var setup = await CreateFromUrlAsync(creator, website.Port);
        Assert.Equal(EngagementState.Draft, setup.Engagement.State);
        Assert.Equal("Draft", setup.DraftRoe.Status.ToString());

        await using (var scope = custom.Services.CreateAsyncScope())
        {
            var budgets = scope.ServiceProvider
                .GetRequiredService<Trex.Application.Llm.BudgetService>();
            await budgets.ConfigureAsync(
                tenant,
                setup.Engagement.Id,
                engagementTokenCap: 100_000,
                engagementTurnCap: 20,
                workerTokenCap: 100_000,
                workerTurnCap: 20,
                wrapUpThresholdPercent: 10,
                new Trex.Application.Engagements.ActorContext(
                    "operator-1", Trex.Domain.Audit.AuditActorCategory.Human),
                "budget");
        }

        var selfApproval = await creator.PostAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/roe/{setup.DraftRoe.Version}/approve",
            null);
        Assert.Equal(HttpStatusCode.Forbidden, selfApproval.StatusCode);

        await TransitionAsync(creator, setup.Engagement.Id, "submit");
        await TransitionAsync(reviewer, setup.Engagement.Id, "approve");
        var roeApproval = await reviewer.PostAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/roe/{setup.DraftRoe.Version}/approve",
            null);
        await EnsureSuccessAsync(roeApproval);
        await TransitionAsync(creator, setup.Engagement.Id, "start");

        var cycle = await PostAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle", new { });
        var auditAfterCycle = await GetAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/audit");
        var auditText = string.Join(
            " | ",
            auditAfterCycle.EnumerateArray().Select(entry =>
                $"{entry.GetProperty("action").GetString()}: {entry.GetProperty("reason").GetString()}"));
        Assert.True(
            cycle.GetProperty("status").GetString() == "Completed",
            $"cycle={cycle.GetRawText()} audit={auditText}");
        Assert.True(cycle.GetProperty("executedIntents").GetInt32() >= 1);

        var traffic = await GetAsync<JsonElement>(
            creator, $"/api/traffic?engagementId={setup.Engagement.Id}");
        var flows = traffic.GetProperty("items").EnumerateArray().ToArray();
        Assert.NotEmpty(flows);
        var flow = flows[0];
        Assert.Equal("127.0.0.1", flow.GetProperty("host").GetString());
        Assert.NotEqual(JsonValueKind.Null, flow.GetProperty("evidenceId").ValueKind);
        var responseHeaders = flow.GetProperty("redactedResponseHeaders").GetString() ?? string.Empty;
        Assert.Contains("[redacted]", responseHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("supersecret", responseHeaders, StringComparison.Ordinal);

        var findings = await GetAsync<JsonElement>(
            creator, $"/api/governance/findings?engagementId={setup.Engagement.Id}");
        var items = findings.GetProperty("items").EnumerateArray().ToArray();
        Assert.NotEmpty(items);
        Assert.All(items, item => Assert.Equal("Proposed", item.GetProperty("status").GetString()));
        Assert.Contains(
            items,
            item => item.GetProperty("title").GetString() == "Cookie Missing HttpOnly Flag");

        var graph = await GetAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/graph");
        Assert.NotEmpty(graph.GetProperty("assets").EnumerateArray());

        Assert.Contains(probe.DeniedRequests, entry => entry.Contains("blocked.test", StringComparison.Ordinal));
        Assert.Contains("403", probe.DeniedResponse, StringComparison.Ordinal);

        Assert.Contains(
            auditAfterCycle.EnumerateArray(),
            entry => (entry.GetProperty("reason").GetString() ?? string.Empty)
                .Contains("blocked.test", StringComparison.Ordinal));

        await PostAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/stop",
            new { reason = "e2e stop" });
        var blocked = await creator.PostAsJsonAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle",
            new { },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
    }

    private static string PlannerResponse(int port) => JsonSerializer.Serialize(new
    {
        version = 1,
        rationale = "Inspect the loopback target with the passive web tool.",
        intents = new[]
        {
            new
            {
                kind = "Recon",
                goal = "Inspect the local web target",
                target = new { host = "127.0.0.1", port },
                action = new { name = "web.http_inspect", @class = "Passive" },
                rationale = "Collect headers and cookie flags without changing state."
            }
        },
        toolCalls = Array.Empty<object>()
    });

    private const string WorkerResponse =
        """{"version":1,"rationale":"Execute the intent.","intents":[],"toolCalls":[]}""";

    private static async Task<UrlEngagementSetupResponse> CreateFromUrlAsync(
        HttpClient client,
        int port)
    {
        var now = DateTimeOffset.UtcNow;
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            new CreateUrlEngagementRequest(
                $"http://127.0.0.1:{port}/",
                null,
                "Example Customer Security",
                new string('d', 64),
                "signature-id=e2e",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC"),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;
    }

    private static async Task TransitionAsync(HttpClient client, Guid id, string action)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/{action}", new { }, JsonOptions);
        await EnsureSuccessAsync(response);
    }

    private static HttpClient Client(WebApplicationFactory<Program> custom, string actor, string tenant)
    {
        var client = custom.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actor);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenant);
        return client;
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new Xunit.Sdk.XunitException(
                $"Expected success but got {(int)response.StatusCode}: {body}");
        }
    }

    private sealed class FixedChatClientProvider(IChatClient client) : IChatClientProvider
    {
        public IReadOnlyList<string> ProviderNames => ["mock"];

        public IChatClient GetClient(string providerName) => client;
    }

    private sealed record ScanProbeState
    {
        public List<string> DeniedRequests { get; } = [];

        public string DeniedResponse { get; set; } = string.Empty;
    }

    /// <summary>
    /// Runs the real clean-room scanner through a real engagement-bound egress proxy, and
    /// probes an out-of-scope host so the proxy denial/audit path is exercised too.
    /// </summary>
    private sealed class LocalScannerSandbox(
        IEgressAuthorizer authorizer,
        ScanProbeState probe) : IToolExecutionSandbox
    {
        public Task<ToolExecutionResult> ExecuteAsync(
            ToolDefinition tool,
            JsonElement arguments,
            CancellationToken cancellationToken = default) =>
            throw new SandboxException("Engagement context is required.");

        public async Task<ToolExecutionResult> ExecuteAsync(
            ToolDefinition tool,
            JsonElement arguments,
            ToolExecutionContext context,
            CancellationToken cancellationToken = default)
        {
            await using var proxy = new EgressProxyServer(
                authorizer,
                new EgressProxyOptions
                {
                    TenantId = context.TenantId,
                    EngagementId = context.EngagementId,
                    CorrelationId = context.CorrelationId,
                    BindAddress = "127.0.0.1"
                });
            proxy.Start();
            using var fetcher = new HttpFetcher(
                proxy: $"http://127.0.0.1:{proxy.Endpoint!.Port}");

            var output = await WebScannerRunner
                .RunAsync(tool.RemoteName, arguments, fetcher, cancellationToken)
                .ConfigureAwait(false);

            var forbidden = await ProbeAsync(
                proxy,
                "GET http://blocked.test/ HTTP/1.1\r\nHost: blocked.test\r\nConnection: close\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            probe.DeniedRequests.Add("blocked.test");
            probe.DeniedResponse = forbidden;

            return new ToolExecutionResult(
                false,
                JsonSerializer.Serialize(output, ScannerJsonOptions),
                []);
        }

        private static async Task<string> ProbeAsync(
            EgressProxyServer proxy,
            string request,
            CancellationToken cancellationToken)
        {
            using var client = new TcpClient();
            await client
                .ConnectAsync(proxy.Endpoint!.Address, proxy.Endpoint.Port, cancellationToken)
                .ConfigureAwait(false);
            var stream = client.GetStream();
            await stream
                .WriteAsync(Encoding.ASCII.GetBytes(request), cancellationToken)
                .ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Deterministic loopback target used as the only assessment destination.</summary>
    private sealed class LoopbackWebsite : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _shutdown = new();
        private readonly Task _loop;

        public LoopbackWebsite()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = AcceptAsync();
        }

        public int Port { get; }

        public async ValueTask DisposeAsync()
        {
            await _shutdown.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (SocketException)
            {
                // Expected when the listener is stopped.
            }

            _shutdown.Dispose();
        }

        private async Task AcceptAsync()
        {
            while (!_shutdown.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_shutdown.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (SocketException)
                {
                    return;
                }

                _ = HandleAsync(client);
            }
        }

        private static async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync();
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                {
                }

                var path = requestLine?.Split(' ').ElementAtOrDefault(1) ?? "/";
                var (status, extraHeaders, body) = Route(path);
                var head = $"HTTP/1.1 {status}\r\n"
                    + "Content-Type: text/html; charset=utf-8\r\n"
                    + $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n"
                    + "Connection: close\r\n"
                    + extraHeaders
                    + "\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(Encoding.UTF8.GetBytes(body));
            }
        }

        private static (string Status, string ExtraHeaders, string Body) Route(string path) =>
            path switch
            {
                "/" => (
                    "200 OK",
                    "Server: E2EFixture/1.0\r\n"
                    + "Set-Cookie: session=supersecret; Path=/\r\n",
                    """
                    <html><body>
                      <a href="/about">About</a>
                      <a href="/login">Login</a>
                    </body></html>
                    """),
                "/about" => (
                    "200 OK",
                    "Server: E2EFixture/1.0\r\n",
                    "<html><body><a href=\"/\">Home</a></body></html>"),
                "/login" => (
                    "200 OK",
                    "Server: E2EFixture/1.0\r\n",
                    "<html><body><form action=\"/login\"><input name=\"user\" /></form></body></html>"),
                _ => ("404 Not Found", string.Empty, "<html><body>not found</body></html>")
            };
    }
}