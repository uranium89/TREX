using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using Trex.Application.Sandbox;
using Trex.Infrastructure.Sandbox;
using Trex.WebScanner;

namespace Trex.Infrastructure.Tests.Tools;

public sealed class WebScannerTests
{
    private static readonly Guid EngagementId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public async Task Http_inspect_reports_missing_headers_insecure_cookie_and_banner()
    {
        await using var website = new LoopbackWebsite();
        var authorizer = new StubAuthorizer
        {
            Allow = { [("127.0.0.1", website.Port)] = [IPAddress.Loopback] }
        };
        await using var proxy = StartProxy(authorizer);
        using var fetcher = CreateFetcher(proxy);

        var result = await WebScannerRunner.RunAsync(
            WebScannerRunner.HttpInspectTool, TargetArgs(website.Port, "/"), fetcher);

        Assert.NotEmpty(result.Flows);
        var titles = result.CandidateFindings.Select(finding => finding.Title).ToArray();
        Assert.Contains("Missing Content-Security-Policy", titles);
        Assert.Contains("Cookie Missing HttpOnly Flag", titles);
        Assert.Contains("Cookie Missing Secure Flag", titles);
        Assert.Contains("Server Version Disclosure", titles);

        var flow = result.Flows[0];
        Assert.DoesNotContain(
            "supersecret", flow.ResponseHeaders["Set-Cookie"], StringComparison.Ordinal);
        Assert.Contains(
            "[redacted]", flow.ResponseHeaders["Set-Cookie"], StringComparison.Ordinal);

        var captured = string.Join(
            "\n",
            result.Flows.Select(item => item.RawResponseHead + "\n" + item.ResponseBodyExcerpt));
        foreach (var finding in result.CandidateFindings)
        {
            Assert.Contains(finding.EvidenceQuote, captured, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Crawl_stays_on_the_target_origin_and_respects_max_pages()
    {
        await using var website = new LoopbackWebsite();
        var authorizer = new StubAuthorizer
        {
            Allow = { [("127.0.0.1", website.Port)] = [IPAddress.Loopback] }
        };
        await using var proxy = StartProxy(authorizer);
        using var fetcher = CreateFetcher(proxy);

        var result = await WebScannerRunner.RunAsync(
            WebScannerRunner.CrawlLinksTool,
            TargetArgs(website.Port, "/", maxPages: 2),
            fetcher);

        Assert.Equal(2, result.Flows.Count);
        Assert.All(
            result.Flows,
            flow => Assert.StartsWith(
                $"http://127.0.0.1:{website.Port}",
                flow.Url,
                StringComparison.OrdinalIgnoreCase));
        Assert.All(
            result.DiscoveredEndpoints,
            endpoint => Assert.StartsWith(
                $"http://127.0.0.1:{website.Port}",
                endpoint.Url,
                StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            result.DiscoveredEndpoints,
            endpoint => endpoint.Url.Contains("example.invalid", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Redirects_to_another_host_are_not_followed()
    {
        await using var website = new LoopbackWebsite();
        var authorizer = new StubAuthorizer
        {
            Allow = { [("127.0.0.1", website.Port)] = [IPAddress.Loopback] }
        };
        await using var proxy = StartProxy(authorizer);
        using var fetcher = CreateFetcher(proxy);

        var result = await WebScannerRunner.RunAsync(
            WebScannerRunner.HttpInspectTool, TargetArgs(website.Port, "/redirect-out"), fetcher);

        Assert.Single(result.Flows);
        Assert.Equal(302, result.Flows[0].StatusCode);
    }

    [Fact]
    public async Task A_denying_proxy_fails_closed_without_reaching_the_target()
    {
        await using var website = new LoopbackWebsite();
        await using var proxy = StartProxy(new StubAuthorizer());
        using var fetcher = CreateFetcher(proxy);

        var result = await WebScannerRunner.RunAsync(
            WebScannerRunner.HttpInspectTool, TargetArgs(website.Port, "/"), fetcher);

        Assert.All(result.Flows, flow => Assert.Equal(403, flow.StatusCode));
        Assert.Equal(0, website.Requests);
    }

    [Fact]
    public async Task An_unreachable_proxy_fails_instead_of_connecting_directly()
    {
        await using var website = new LoopbackWebsite();
        var unavailable = FreePort();
        using var fetcher = new HttpFetcher(proxy: $"http://127.0.0.1:{unavailable}");

        await Assert.ThrowsAnyAsync<HttpRequestException>(
            () => WebScannerRunner.RunAsync(
                WebScannerRunner.HttpInspectTool, TargetArgs(website.Port, "/"), fetcher));
        Assert.Equal(0, website.Requests);
    }

    [Fact]
    public void A_missing_proxy_is_rejected()
    {
        Assert.Throws<ScannerException>(() => new HttpFetcher(proxy: " "));
    }

    [Fact]
    public async Task Passive_checks_flag_captured_issues_without_issuing_requests()
    {
        var arguments = JsonSerializer.SerializeToElement(new
        {
            host = "127.0.0.1",
            port = 8080,
            responses = new[]
            {
                new
                {
                    url = "https://127.0.0.1:8080/",
                    statusLine = "HTTP/1.1 200 OK",
                    headers = Array.Empty<object>(),
                    body = "<html><script src=\"http://insecure.test/app.js\"></script></html>"
                }
            }
        });

        var result = await WebScannerRunner.RunAsync(
            WebScannerRunner.PassiveChecksTool, arguments);

        Assert.Empty(result.Flows);
        Assert.Contains(result.CandidateFindings, finding => finding.Title == "Mixed Content");
        Assert.Contains(
            result.CandidateFindings,
            finding => finding.Title == "Missing Anti-Clickjacking Header");
    }

    [Fact]
    public async Task Response_bodies_are_read_only_up_to_the_cap()
    {
        await using var website = new LoopbackWebsite();
        var authorizer = new StubAuthorizer
        {
            Allow = { [("127.0.0.1", website.Port)] = [IPAddress.Loopback] }
        };
        await using var proxy = StartProxy(authorizer);
        using var fetcher = CreateFetcher(proxy);

        var result = await WebScannerRunner.RunAsync(
            WebScannerRunner.HttpInspectTool, TargetArgs(website.Port, "/huge"), fetcher);

        var flow = Assert.Single(result.Flows);
        Assert.Equal(HttpFetcher.MaxBodyBytes, flow.ResponseSizeBytes);
    }

    private static HttpFetcher CreateFetcher(EgressProxyServer proxy) =>
        new(proxy: $"http://127.0.0.1:{proxy.Endpoint!.Port}");

    private static EgressProxyServer StartProxy(IEgressAuthorizer authorizer)
    {
        var proxy = new EgressProxyServer(
            authorizer,
            new EgressProxyOptions
            {
                TenantId = "tenant-a",
                EngagementId = EngagementId,
                BindAddress = "127.0.0.1"
            });
        proxy.Start();
        return proxy;
    }

    private static JsonElement TargetArgs(
        int port,
        string path,
        int? maxPages = null)
    {
        var value = maxPages is null
            ? (object)new { host = "127.0.0.1", port, scheme = "http", path }
            : new { host = "127.0.0.1", port, scheme = "http", path, maxPages = maxPages.Value };
        return JsonSerializer.SerializeToElement(value);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class StubAuthorizer : IEgressAuthorizer
    {
        public Dictionary<(string Host, int Port), IReadOnlyList<IPAddress>> Allow { get; } = [];

        public Task<EgressAuthorization> AuthorizeAsync(
            string tenantId,
            Guid engagementId,
            string host,
            int port,
            string correlationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                Allow.TryGetValue((host, port), out var addresses)
                    ? EgressAuthorization.Allow(
                        "scope", host, port, addresses, "test allow", "roe:test")
                    : EgressAuthorization.Deny("scope", host, port, "test deny"));
    }

    /// <summary>A deterministic loopback website used as the only assessment target.</summary>
    private sealed class LoopbackWebsite : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _shutdown = new();
        private readonly Task _loop;
        private int _requests;

        public LoopbackWebsite()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = AcceptAsync();
        }

        public int Port { get; }

        public int Requests => Volatile.Read(ref _requests);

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

        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                Interlocked.Increment(ref _requests);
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
                try
                {
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(body));
                }
                catch (IOException)
                {
                    // The scanner stopped reading at its body cap.
                }
            }
        }

        private static (string Status, string ExtraHeaders, string Body) Route(string path) => path switch
        {
            "/" => (
                "200 OK",
                "Server: FixtureServer/9.9\r\n"
                + "X-Powered-By: Fixture\r\n"
                + "Set-Cookie: session=supersecret; Path=/\r\n",
                """
                <html><body>
                  <a href="/about">About</a>
                  <a href="/login">Login</a>
                  <a href="http://example.invalid/evil">External</a>
                </body></html>
                """),
            "/about" => (
                "200 OK",
                "Server: FixtureServer/9.9\r\n",
                "<html><body><a href=\"/\">Home</a></body></html>"),
            "/login" => (
                "200 OK",
                "Server: FixtureServer/9.9\r\n",
                "<html><body><form action=\"/login\"><input name=\"user\" /></form></body></html>"),
            "/redirect-out" => (
                "302 Found",
                "Location: http://127.0.0.2:1/\r\n",
                string.Empty),
            "/huge" => ("200 OK", string.Empty, new string('x', 1024 * 1024)),
            _ => ("404 Not Found", string.Empty, "<html><body>not found</body></html>")
        };
    }
}