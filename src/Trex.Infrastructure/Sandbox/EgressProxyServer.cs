using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

using Trex.Application.Sandbox;

namespace Trex.Infrastructure.Sandbox;

/// <summary>One proxy instance bound to a single tenant/engagement.</summary>
public sealed record EgressProxyOptions
{
    public required string TenantId { get; init; }

    public required Guid EngagementId { get; init; }

    public string CorrelationId { get; init; } = "egress-proxy";

    public string BindAddress { get; init; } = "127.0.0.1";

    /// <summary>Zero binds an ephemeral port (useful for tests and sidecars).</summary>
    public int Port { get; init; }

    public int MaxRequestHeaderBytes { get; init; } = 16 * 1024;

    public int MaxRequestBodyBytes { get; init; } = 16 * 1024 * 1024;

    public int MaxConnections { get; init; } = 64;

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// When set, every client must present <c>Proxy-Authorization: Basic</c> for user
    /// <c>lease</c> and this credential. The lease manager generates one secret per lease and
    /// hands it only to that lease's container.
    /// </summary>
    public string? RequiredCredential { get; init; }
}

/// <summary>
/// Minimal fail-closed HTTP proxy for assessment traffic. It supports <c>CONNECT</c> (the
/// normal browser/TLS path) and absolute-form plain HTTP. Every connection and every
/// plain-HTTP redirect is authorized independently; the destination address is taken from
/// the authorization decision and the host is never re-resolved. Protocol upgrades
/// (WebSockets), userinfo, ambiguous authorities, and unsupported transfer codings are
/// explicitly denied.
/// </summary>
public sealed class EgressProxyServer : IAsyncDisposable
{
    private readonly IEgressAuthorizer _authorizer;
    private readonly EgressProxyOptions _options;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly SemaphoreSlim _connections;
    private readonly ConcurrentDictionary<int, Task> _workers = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private int _nextWorker;
    private int _stopped;

    public EgressProxyServer(IEgressAuthorizer authorizer, EgressProxyOptions options)
    {
        _authorizer = authorizer ?? throw new ArgumentNullException(nameof(authorizer));
        _options = Validate(options ?? throw new ArgumentNullException(nameof(options)));
        _connections = new SemaphoreSlim(_options.MaxConnections, _options.MaxConnections);
    }

    public IPEndPoint? Endpoint { get; private set; }

    public void Start()
    {
        if (_listener is not null)
        {
            throw new InvalidOperationException("The egress proxy is already started.");
        }

        var address = IPAddress.Parse(_options.BindAddress);
        var listener = new TcpListener(address, _options.Port);
        listener.Start();
        _listener = listener;
        Endpoint = (IPEndPoint)listener.LocalEndpoint;
        _acceptLoop = AcceptLoopAsync(_shutdown.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        _shutdown.Cancel();
        _listener?.Stop();

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected shutdown path.
            }
        }

        var workers = _workers.Values.ToArray();
        if (workers.Length > 0)
        {
            try
            {
                await Task.WhenAll(workers).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected shutdown path.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _shutdown.Dispose();
        _connections.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await _connections.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                client.Dispose();
                return;
            }

            var id = Interlocked.Increment(ref _nextWorker);
            _workers[id] = HandleClientSafeAsync(client, cancellationToken)
                .ContinueWith(
                    completed => _workers.TryRemove(id, out var ignored),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
        }
    }

    private async Task HandleClientSafeAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            await HandleClientAsync(client, cancellationToken).ConfigureAwait(false);
        }
        catch (ProtocolException exception)
        {
            try
            {
                await WriteErrorAsync(
                    client.GetStream(),
                    exception.StatusCode,
                    exception.Message,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The client is already gone.
            }
        }
#pragma warning disable CA1031 // A proxy must isolate every client failure; none may escape the accept loop.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            if (exception is OperationCanceledException)
            {
                return;
            }

            try
            {
                await WriteErrorAsync(
                    client.GetStream(),
                    502,
                    "The egress proxy could not complete the connection.",
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The client is already gone; nothing else to do.
            }
        }
        finally
        {
            client.Dispose();
            _connections.Release();
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var idle = new IdleTimeout(_options.IdleTimeout, cancellationToken);
        var token = idle.Token;

        var stream = client.GetStream();
        var (head, leftover) = await ReadHeadAsync(stream, token).ConfigureAwait(false);
        idle.Reset();
        var parsed = ParseHead(head);
        if (_options.RequiredCredential is { Length: > 0 } requiredCredential
            && !HasValidProxyCredential(parsed, requiredCredential))
        {
            await WriteErrorAsync(
                stream,
                407,
                "Proxy authentication is required for this lease.",
                token).ConfigureAwait(false);
            return;
        }
        if (parsed.Headers.TryGetValue("upgrade", out _))
        {
            await WriteErrorAsync(
                stream,
                403,
                "Protocol upgrades, including WebSockets, are explicitly denied by the egress proxy.",
                token).ConfigureAwait(false);
            return;
        }

        if (string.Equals(parsed.Method, "CONNECT", StringComparison.Ordinal))
        {
            await HandleConnectAsync(stream, parsed.Target, leftover, idle.Reset, token)
                .ConfigureAwait(false);
            return;
        }

        if (!IsForwardableMethod(parsed.Method))
        {
            await WriteErrorAsync(stream, 405, "The proxy method is not supported.", token)
                .ConfigureAwait(false);
            return;
        }

        await HandleForwardAsync(stream, parsed, leftover, idle.Reset, token).ConfigureAwait(false);
    }

    private async Task HandleConnectAsync(
        Stream client,
        string target,
        byte[] leftover,
        Action onActivity,
        CancellationToken cancellationToken)
    {
        var (host, port) = ParseAuthority(target);
        var authorization = await AuthorizeAsync(host, port, client, cancellationToken)
            .ConfigureAwait(false);
        if (authorization is null)
        {
            return;
        }

        using var upstream = await ConnectAsync(
            authorization.ConnectAddresses, port, cancellationToken).ConfigureAwait(false);

        await WriteAsciiAsync(
            client,
            "HTTP/1.1 200 Connection Established\r\nProxy-Agent: trex-egress\r\n\r\n",
            cancellationToken).ConfigureAwait(false);
        if (leftover.Length > 0)
        {
            await client.WriteAsync(leftover, cancellationToken).ConfigureAwait(false);
        }

        await RelayAsync(client, upstream.GetStream(), onActivity, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task HandleForwardAsync(
        Stream client,
        ParsedHead parsed,
        byte[] leftover,
        Action onActivity,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(parsed.Target, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, "http", StringComparison.Ordinal)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrEmpty(uri.Host))
        {
            await WriteErrorAsync(
                client,
                400,
                "Only absolute-form http:// requests are accepted; use CONNECT for TLS.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (uri.AbsolutePath.Length == 0)
        {
            await WriteErrorAsync(client, 400, "The request path is ambiguous.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (parsed.Headers.ContainsKey("transfer-encoding")
            && parsed.Headers.ContainsKey("content-length"))
        {
            await WriteErrorAsync(
                client,
                400,
                "Ambiguous request framing is denied.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (parsed.Headers.TryGetValue("transfer-encoding", out var transferEncoding)
            && !string.Equals(transferEncoding, "identity", StringComparison.OrdinalIgnoreCase))
        {
            await WriteErrorAsync(
                client,
                501,
                "Transfer-Encoding is explicitly unsupported by the egress proxy.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!TryReadContentLength(parsed.Headers, out var contentLength, out var framingError))
        {
            await WriteErrorAsync(client, 400, framingError, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (contentLength > _options.MaxRequestBodyBytes)
        {
            await WriteErrorAsync(client, 413, "The request body is too large.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var port = uri.IsDefaultPort ? 80 : uri.Port;
        var authorization = await AuthorizeAsync(uri.Host, port, client, cancellationToken)
            .ConfigureAwait(false);
        if (authorization is null)
        {
            return;
        }

        using var upstream = await ConnectAsync(
            authorization.ConnectAddresses, port, cancellationToken).ConfigureAwait(false);
        var upstreamStream = upstream.GetStream();

        var request = BuildForwardRequest(parsed, uri, host: uri.Host, port: port, contentLength);
        await upstreamStream.WriteAsync(request, cancellationToken).ConfigureAwait(false);

        if (contentLength > 0)
        {
            var fromLeftover = Math.Min(leftover.Length, contentLength);
            if (fromLeftover > 0)
            {
                await upstreamStream
                    .WriteAsync(leftover.AsMemory(0, fromLeftover), cancellationToken)
                    .ConfigureAwait(false);
            }

            var remaining = contentLength - fromLeftover;
            if (remaining > 0)
            {
                await CopyExactlyAsync(client, upstreamStream, remaining, onActivity, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await RelayResponseAsync(upstreamStream, client, onActivity, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<EgressAuthorization?> AuthorizeAsync(
        string host,
        int port,
        Stream client,
        CancellationToken cancellationToken)
    {
        EgressAuthorization authorization;
        try
        {
            authorization = await _authorizer
                .AuthorizeAsync(
                    _options.TenantId,
                    _options.EngagementId,
                    host,
                    port,
                    _options.CorrelationId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // Authorization failure must fail closed, never fall through.
        catch (Exception)
#pragma warning restore CA1031
        {
            await WriteErrorAsync(
                client,
                502,
                "Egress authorization failed closed.",
                cancellationToken).ConfigureAwait(false);
            return null;
        }

        if (!authorization.IsAllowed)
        {
            await WriteErrorAsync(client, 403, authorization.Reason, cancellationToken)
                .ConfigureAwait(false);
            return null;
        }

        if (authorization.ConnectAddresses.Count == 0)
        {
            await WriteErrorAsync(
                client,
                502,
                "Egress authorization produced no connectable address.",
                cancellationToken).ConfigureAwait(false);
            return null;
        }

        return authorization;
    }

    private async Task<TcpClient> ConnectAsync(
        IReadOnlyList<IPAddress> addresses,
        int port,
        CancellationToken cancellationToken)
    {
        Exception? last = null;
        foreach (var address in addresses)
        {
            var upstream = new TcpClient(address.AddressFamily);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(_options.ConnectTimeout);
                await upstream.ConnectAsync(address, port, timeout.Token).ConfigureAwait(false);
                return upstream;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                upstream.Dispose();
                last = new TimeoutException("The egress connection timed out.");
            }
            catch (SocketException exception)
            {
                upstream.Dispose();
                last = exception;
            }
        }

        throw new SandboxException("The authorized egress destination was unreachable.", last);
    }

    private static async Task RelayAsync(
        Stream client,
        Stream upstream,
        Action onActivity,
        CancellationToken cancellationToken)
    {
        using var relay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clientToUpstream = PumpAsync(client, upstream, onActivity, relay.Token);
        var upstreamToClient = PumpAsync(upstream, client, onActivity, relay.Token);
        _ = await Task.WhenAny(clientToUpstream, upstreamToClient).ConfigureAwait(false);
        relay.Cancel();
        try
        {
            await Task.WhenAll(clientToUpstream, upstreamToClient).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            // Normal when either side of the tunnel closes.
        }
    }

    private static async Task RelayResponseAsync(
        Stream upstream,
        Stream client,
        Action onActivity,
        CancellationToken cancellationToken)
    {
        try
        {
            await PumpAsync(upstream, client, onActivity, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            // A closed client or upstream ends the response; the socket is disposed by the caller.
        }
    }

    private static async Task CopyExactlyAsync(
        Stream source,
        Stream destination,
        long count,
        Action onActivity,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        var remaining = count;
        while (remaining > 0)
        {
            var read = await source
                .ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("The client closed before sending the declared request body.");
            }

            onActivity();
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            remaining -= read;
        }
    }

    /// <summary>Copies one direction and reports activity so the idle timer can be reset.</summary>
    private static async Task PumpAsync(
        Stream source,
        Stream destination,
        Action onActivity,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return;
            }

            onActivity();
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Cancels after a period without activity. Each successful read or write resets the
    /// timer, so a slow but progressing transfer is not cut at a fixed wall-clock limit.
    /// </summary>
    private sealed class IdleTimeout : IDisposable
    {
        private readonly CancellationTokenSource _source;
        private readonly Timer _timer;
        private readonly TimeSpan _timeout;

        public IdleTimeout(TimeSpan timeout, CancellationToken cancellationToken)
        {
            _timeout = timeout;
            _source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _timer = new Timer(
                _ => _source.Cancel(), state: null, timeout, Timeout.InfiniteTimeSpan);
        }

        public CancellationToken Token => _source.Token;

        public void Reset()
        {
            try
            {
                _timer.Change(_timeout, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // The connection already ended.
            }
        }

        public void Dispose()
        {
            _timer.Dispose();
            _source.Dispose();
        }
    }

    private static byte[] BuildForwardRequest(
        ParsedHead parsed,
        Uri uri,
        string host,
        int port,
        int contentLength)
    {
        var builder = new StringBuilder();
        builder.Append(parsed.Method)
            .Append(' ')
            .Append(uri.PathAndQuery)
            .Append(" HTTP/1.1\r\n");

        foreach (var (name, value) in parsed.Headers)
        {
            if (name is "proxy-connection" or "proxy-authorization" or "connection"
                or "keep-alive" or "upgrade" or "host" or "content-length")
            {
                continue;
            }

            builder.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        var hostHeader = port == 80 ? host : $"{host}:{port.ToString(CultureInfo.InvariantCulture)}";
        builder.Append("Host: ").Append(hostHeader).Append("\r\n");
        if (contentLength > 0)
        {
            builder.Append("Content-Length: ")
                .Append(contentLength.ToString(CultureInfo.InvariantCulture))
                .Append("\r\n");
        }

        builder.Append("Connection: close\r\n\r\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static bool TryReadContentLength(
        IReadOnlyDictionary<string, string> headers,
        out int contentLength,
        out string error)
    {
        contentLength = 0;
        error = string.Empty;
        if (!headers.TryGetValue("content-length", out var value))
        {
            return true;
        }

        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength)
            || contentLength < 0)
        {
            error = "Invalid Content-Length.";
            return false;
        }

        return true;
    }

    private static bool IsForwardableMethod(string method) =>
        method is "GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE" or "OPTIONS";

    private static (string Host, int Port) ParseAuthority(string target)
    {
        if (string.IsNullOrWhiteSpace(target)
            || target.Contains('@', StringComparison.Ordinal)
            || target.Contains('/', StringComparison.Ordinal)
            || target.Contains('?', StringComparison.Ordinal)
            || target.Contains('#', StringComparison.Ordinal)
            || target.Contains('\\', StringComparison.Ordinal)
            || target.Any(char.IsWhiteSpace))
        {
            throw new ProtocolException(400, "The CONNECT authority is ambiguous.");
        }

        string host;
        string portText;
        if (target.StartsWith('['))
        {
            var close = target.IndexOf(']', StringComparison.Ordinal);
            if (close <= 1 || close == target.Length - 1 || target[close + 1] != ':')
            {
                throw new ProtocolException(400, "The IPv6 authority is malformed.");
            }

            host = target[1..close];
            portText = target[(close + 2)..];
        }
        else
        {
            var separator = target.LastIndexOf(':');
            if (separator <= 0 || separator == target.Length - 1)
            {
                throw new ProtocolException(400, "The CONNECT authority must include a port.");
            }

            host = target[..separator];
            portText = target[(separator + 1)..];
            if (host.Contains(':', StringComparison.Ordinal))
            {
                throw new ProtocolException(400, "IPv6 targets must be bracketed.");
            }
        }

        if (host.Length == 0
            || !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port is < 1 or > 65535)
        {
            throw new ProtocolException(400, "The CONNECT port is invalid.");
        }

        return (host, port);
    }

    private async Task<(string Head, byte[] Leftover)> ReadHeadAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[_options.MaxRequestHeaderBytes + 4];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream
                .ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            var end = FindHeaderEnd(buffer.AsSpan(0, total));
            if (end >= 0)
            {
                var head = Encoding.ASCII.GetString(buffer, 0, end);
                var leftover = buffer.AsSpan(end + 4, total - end - 4).ToArray();
                return (head, leftover);
            }
        }

        throw new ProtocolException(400, "Request headers were incomplete or too large.");
    }

    private static int FindHeaderEnd(ReadOnlySpan<byte> data)
    {
        for (var index = 0; index + 3 < data.Length; index++)
        {
            if (data[index] == (byte)'\r'
                && data[index + 1] == (byte)'\n'
                && data[index + 2] == (byte)'\r'
                && data[index + 3] == (byte)'\n')
            {
                return index;
            }
        }

        return -1;
    }

    private static ParsedHead ParseHead(string head)
    {
        var lines = head.Split("\r\n", StringSplitOptions.None);
        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length != 3
            || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            throw new ProtocolException(400, "The request line is malformed.");
        }

        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':', StringComparison.Ordinal);
            if (separator <= 0)
            {
                throw new ProtocolException(400, "A request header is malformed.");
            }

            var name = line[..separator].Trim().ToLowerInvariant();
            var value = line[(separator + 1)..].Trim();
            if (name.Length == 0 || !name.All(IsTokenCharacter))
            {
                throw new ProtocolException(400, "A request header name is invalid.");
            }

            if (name.Contains('\0')
                || value.Contains('\0')
                || value.Contains('\r')
                || value.Contains('\n'))
            {
                // Embedded CR/LF would smuggle a second request when written upstream.
                throw new ProtocolException(400, "A request header contains a control character.");
            }

            if (headers.TryGetValue(name, out var existing)
                && name is "content-length" or "host"
                && !string.Equals(existing, value, StringComparison.Ordinal))
            {
                throw new ProtocolException(400, "A security-sensitive header is duplicated.");
            }

            headers[name] = value;
        }

        return new ParsedHead(requestLine[0].ToUpperInvariant(), requestLine[1], headers);
    }

    private static bool HasValidProxyCredential(ParsedHead parsed, string expected)
    {
        if (!parsed.Headers.TryGetValue("proxy-authorization", out var provided)
            || string.IsNullOrWhiteSpace(provided))
        {
            return false;
        }

        var expectedHeader = "Basic " + Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"lease:{expected}"));
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided.Trim()),
            Encoding.UTF8.GetBytes(expectedHeader));
    }

    private static bool IsTokenCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character)
        || character is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-'
            or '.' or '^' or '_' or '`' or '|' or '~';

    private static async Task WriteErrorAsync(
        Stream stream,
        int status,
        string reason,
        CancellationToken cancellationToken)
    {
        var safe = reason.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
        if (safe.Length > 500)
        {
            safe = safe[..500];
        }

        var body = Encoding.UTF8.GetBytes(safe);
        var header = string.Create(
            CultureInfo.InvariantCulture,
            $"HTTP/1.1 {status} Egress Denied\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), cancellationToken)
            .ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
    }

    private static Task WriteAsciiAsync(
        Stream stream,
        string value,
        CancellationToken cancellationToken) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes(value), cancellationToken).AsTask();

    private static EgressProxyOptions Validate(EgressProxyOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.TenantId);
        if (options.EngagementId == Guid.Empty)
        {
            throw new ArgumentException("An egress proxy requires an engagement id.", nameof(options));
        }

        if (!IPAddress.TryParse(options.BindAddress, out _))
        {
            throw new ArgumentException("The proxy bind address must be an IP literal.", nameof(options));
        }

        if (options.Port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The proxy port is invalid.");
        }

        if (options.MaxRequestHeaderBytes is < 1024 or > 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The header limit is invalid.");
        }

        if (options.MaxRequestBodyBytes is < 0 or > 256 * 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The body limit is invalid.");
        }

        if (options.MaxConnections is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The connection limit is invalid.");
        }

        if (options.ConnectTimeout <= TimeSpan.Zero
            || options.IdleTimeout <= TimeSpan.Zero
            || options.ConnectTimeout > TimeSpan.FromMinutes(5)
            || options.IdleTimeout > TimeSpan.FromHours(1))
        {
            throw new ArgumentException("Egress proxy timeouts are outside the permitted bounds.", nameof(options));
        }

        return options;
    }

    private sealed record ParsedHead(
        string Method,
        string Target,
        IReadOnlyDictionary<string, string> Headers);

    private sealed class ProtocolException(int statusCode, string message) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }
}