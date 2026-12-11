using System.Net;
using System.Net.Sockets;
using System.Text;

using Trex.Application.Sandbox;
using Trex.Infrastructure.Sandbox;

namespace Trex.Infrastructure.Tests.Sandbox;

public sealed class EgressProxyServerTests
{
    private static readonly Guid EngagementId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task Connect_to_an_authorized_target_is_tunneled()
    {
        await using var echo = new EchoServer();
        await using var proxy = await StartProxyAsync(new StubAuthorizer
        {
            Allow = { [("echo.test", echo.Port)] = [IPAddress.Loopback] }
        });

        using var client = await ConnectAsync(proxy);
        var stream = client.GetStream();
        await WriteAsync(stream, $"CONNECT echo.test:{echo.Port} HTTP/1.1\r\nHost: echo.test\r\n\r\n");
        var head = await ReadHeadAsync(stream);
        Assert.StartsWith("HTTP/1.1 200", head, StringComparison.Ordinal);

        await WriteAsync(stream, "ping");
        var payload = new byte[4];
        await stream.ReadExactlyAsync(payload);
        Assert.Equal("ping", Encoding.ASCII.GetString(payload));
    }

    [Fact]
    public async Task Connect_to_an_out_of_scope_target_is_denied_before_upstream()
    {
        await using var echo = new EchoServer();
        await using var proxy = await StartProxyAsync(new StubAuthorizer());

        using var client = await ConnectAsync(proxy);
        var stream = client.GetStream();
        await WriteAsync(stream, $"CONNECT echo.test:{echo.Port} HTTP/1.1\r\nHost: echo.test\r\n\r\n");
        var response = await ReadToEndAsync(stream);

        Assert.Contains("403", response, StringComparison.Ordinal);
        Assert.Equal(0, echo.Connections);
    }

    [Fact]
    public async Task Plain_http_forwarding_reaches_the_authorized_upstream_only()
    {
        await using var fixture = new HttpFixture(200, "OK", "fixture-ok");
        await using var proxy = await StartProxyAsync(new StubAuthorizer
        {
            Allow = { [("web.test", fixture.Port)] = [IPAddress.Loopback] }
        });

        var response = await SendAsync(
            proxy, $"GET http://web.test:{fixture.Port}/path?q=1 HTTP/1.1\r\nHost: web.test\r\n\r\n");

        Assert.Contains("200 OK", response, StringComparison.Ordinal);
        Assert.Contains("fixture-ok", response, StringComparison.Ordinal);
        Assert.Equal(1, fixture.Requests);
        Assert.Contains("GET /path?q=1 HTTP/1.1", fixture.LastRequest, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_redirect_target_requires_a_fresh_authorization()
    {
        await using var allowed = new HttpFixture(
            302,
            "Found",
            string.Empty,
            [("Location", "http://other.test/")]);
        await using var blocked = new HttpFixture(200, "OK", "should-not-be-reached");
        var authorizer = new StubAuthorizer
        {
            Allow = { [("allowed.test", allowed.Port)] = [IPAddress.Loopback] }
        };
        await using var proxy = await StartProxyAsync(authorizer);

        var first = await SendAsync(
            proxy, $"GET http://allowed.test:{allowed.Port}/ HTTP/1.1\r\nHost: allowed.test\r\n\r\n");
        Assert.Contains("302", first, StringComparison.Ordinal);
        Assert.Contains("Location: http://other.test/", first, StringComparison.Ordinal);

        var second = await SendAsync(
            proxy, $"GET http://other.test:{blocked.Port}/ HTTP/1.1\r\nHost: other.test\r\n\r\n");
        Assert.Contains("403", second, StringComparison.Ordinal);
        Assert.Equal(0, blocked.Requests);
        Assert.Equal(2, authorizer.Calls.Count);
        Assert.Equal("other.test", authorizer.Calls[1].Host);
    }

    [Fact]
    public async Task The_proxy_connects_to_the_authorized_address_not_a_later_dns_answer()
    {
        await using var first = new EchoServer(IPAddress.Loopback);
        await using var second = new EchoServer(IPAddress.Parse("127.0.0.2"), first.Port);
        var authorizer = new StubAuthorizer
        {
            Allow = { [("changing.test", first.Port)] = [IPAddress.Loopback] }
        };
        await using var proxy = await StartProxyAsync(authorizer);

        using var client = await ConnectAsync(proxy);
        var stream = client.GetStream();
        await WriteAsync(stream, $"CONNECT changing.test:{first.Port} HTTP/1.1\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", await ReadHeadAsync(stream), StringComparison.Ordinal);

        await WriteAsync(stream, "one");
        var payload = new byte[3];
        await stream.ReadExactlyAsync(payload);

        Assert.Equal("one", Encoding.ASCII.GetString(payload));
        Assert.Equal(1, first.Connections);
        Assert.Equal(0, second.Connections);
        Assert.Single(authorizer.Calls);
    }

    [Fact]
    public async Task Protocol_upgrade_is_explicitly_denied()
    {
        await using var proxy = await StartProxyAsync(new StubAuthorizer());

        var response = await SendAsync(
            proxy,
            "GET http://web.test/ws HTTP/1.1\r\nHost: web.test\r\nUpgrade: websocket\r\n\r\n");

        Assert.Contains("403", response, StringComparison.Ordinal);
        Assert.Contains("WebSocket", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CONNECT user@evil.test:443 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT evil.test HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT evil.test:0 HTTP/1.1\r\n\r\n")]
    [InlineData("GET /relative HTTP/1.1\r\n\r\n")]
    public async Task Ambiguous_authorities_and_origin_form_requests_are_rejected(string request)
    {
        await using var proxy = await StartProxyAsync(new StubAuthorizer());

        var response = await SendAsync(proxy, request);

        Assert.Contains("400", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unsupported_request_framing_is_denied()
    {
        await using var proxy = await StartProxyAsync(new StubAuthorizer());

        var response = await SendAsync(
            proxy,
            "POST http://web.test/upload HTTP/1.1\r\nHost: web.test\r\n"
            + "Transfer-Encoding: chunked\r\n\r\n0\r\n\r\n");

        Assert.Contains("501", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Authorization_failure_fails_closed()
    {
        await using var fixture = new HttpFixture(200, "OK", "should-not-be-reached");
        await using var proxy = await StartProxyAsync(new ThrowingAuthorizer());

        var response = await SendAsync(
            proxy, $"GET http://web.test:{fixture.Port}/ HTTP/1.1\r\nHost: web.test\r\n\r\n");

        Assert.Contains("502", response, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Requests);
    }

    [Fact]
    public async Task Bracketed_ipv6_targets_are_parsed_and_authorized()
    {
        EchoServer echo;
        try
        {
            echo = new EchoServer(IPAddress.IPv6Loopback);
        }
        catch (SocketException)
        {
            return; // IPv6 loopback is unavailable in this environment.
        }

        await using var _ = echo;
        await using var proxy = await StartProxyAsync(new StubAuthorizer
        {
            Allow = { [("::1", echo.Port)] = [IPAddress.IPv6Loopback] }
        });

        using var client = await ConnectAsync(proxy);
        var stream = client.GetStream();
        await WriteAsync(stream, $"CONNECT [::1]:{echo.Port} HTTP/1.1\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", await ReadHeadAsync(stream), StringComparison.Ordinal);

        await WriteAsync(stream, "six");
        var payload = new byte[3];
        await stream.ReadExactlyAsync(payload);
        Assert.Equal("six", Encoding.ASCII.GetString(payload));
    }

    private static async Task<EgressProxyServer> StartProxyAsync(IEgressAuthorizer authorizer)
    {
        var proxy = new EgressProxyServer(
            authorizer,
            new EgressProxyOptions
            {
                TenantId = "tenant-a",
                EngagementId = EngagementId
            });
        proxy.Start();
        await Task.Yield();
        return proxy;
    }

    private static async Task<TcpClient> ConnectAsync(EgressProxyServer proxy)
    {
        var client = new TcpClient();
        var endpoint = proxy.Endpoint!;
        await client.ConnectAsync(endpoint.Address, endpoint.Port);
        return client;
    }

    private static async Task<string> SendAsync(EgressProxyServer proxy, string request)
    {
        using var client = await ConnectAsync(proxy);
        var stream = client.GetStream();
        await WriteAsync(stream, request);
        return await ReadToEndAsync(stream);
    }

    private static Task WriteAsync(Stream stream, string value) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes(value)).AsTask();

    private static async Task<string> ReadHeadAsync(Stream stream)
    {
        var buffer = new List<byte>();
        var single = new byte[1];
        while (buffer.Count < 64 * 1024)
        {
            var read = await stream.ReadAsync(single);
            if (read == 0)
            {
                break;
            }

            buffer.Add(single[0]);
            if (buffer.Count >= 4
                && buffer[^4] == (byte)'\r'
                && buffer[^3] == (byte)'\n'
                && buffer[^2] == (byte)'\r'
                && buffer[^1] == (byte)'\n')
            {
                break;
            }
        }

        return Encoding.ASCII.GetString(buffer.ToArray());
    }

    private static async Task<string> ReadToEndAsync(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private sealed class StubAuthorizer : IEgressAuthorizer
    {
        public Dictionary<(string Host, int Port), IReadOnlyList<IPAddress>> Allow { get; } = [];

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
                Allow.TryGetValue((host, port), out var addresses)
                    ? EgressAuthorization.Allow("scope", host, port, addresses, "test allow", "roe:test")
                    : EgressAuthorization.Deny("scope", host, port, "test deny"));
        }
    }

    private sealed class ThrowingAuthorizer : IEgressAuthorizer
    {
        public Task<EgressAuthorization> AuthorizeAsync(
            string tenantId,
            Guid engagementId,
            string host,
            int port,
            string correlationId,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Audit store unavailable.");
    }

    private sealed class EchoServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _shutdown = new();
        private readonly Task _loop;
        private int _connections;

        public EchoServer(IPAddress? address = null, int port = 0)
        {
            _listener = new TcpListener(address ?? IPAddress.Loopback, port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = AcceptAsync();
        }

        public int Port { get; }

        public int Connections => Volatile.Read(ref _connections);

        public async ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException)
            {
                // Shutdown path.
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
                catch (Exception exception) when (
                    exception is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    return;
                }

                _ = EchoAsync(client);
            }
        }

        private async Task EchoAsync(TcpClient client)
        {
            using (client)
            {
                Interlocked.Increment(ref _connections);
                var stream = client.GetStream();
                var buffer = new byte[4096];
                try
                {
                    int read;
                    while ((read = await stream.ReadAsync(buffer, _shutdown.Token)) > 0)
                    {
                        await stream.WriteAsync(buffer.AsMemory(0, read), _shutdown.Token);
                    }
                }
                catch (Exception exception) when (
                    exception is OperationCanceledException or IOException or SocketException)
                {
                    // Client disconnected.
                }
            }
        }
    }

    private sealed class HttpFixture : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _shutdown = new();
        private readonly Task _loop;
        private readonly byte[] _response;
        private int _requests;

        public HttpFixture(
            int status,
            string reason,
            string body,
            IReadOnlyList<(string Name, string Value)>? headers = null)
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

            var bodyBytes = Encoding.UTF8.GetBytes(body);
            var builder = new StringBuilder();
            builder.Append("HTTP/1.1 ")
                .Append(status)
                .Append(' ')
                .Append(reason)
                .Append("\r\nContent-Length: ")
                .Append(bodyBytes.Length)
                .Append("\r\nConnection: close\r\n");
            foreach (var (name, value) in headers ?? [])
            {
                builder.Append(name).Append(": ").Append(value).Append("\r\n");
            }

            builder.Append("\r\n").Append(body);
            _response = Encoding.UTF8.GetBytes(builder.ToString());
            _loop = AcceptAsync();
        }

        public int Port { get; }

        public int Requests => Volatile.Read(ref _requests);

        public string LastRequest { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException)
            {
                // Shutdown path.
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
                catch (Exception exception) when (
                    exception is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    return;
                }

                _ = RespondAsync(client);
            }
        }

        private async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                Interlocked.Increment(ref _requests);
                var stream = client.GetStream();
                var request = await ReadHeadAsync(stream);
                LastRequest = request;
                await stream.WriteAsync(_response, _shutdown.Token);
                await stream.FlushAsync(_shutdown.Token);
            }
        }
    }
}