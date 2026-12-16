using System.Net;
using System.Text;

namespace Trex.WebScanner;

/// <summary>One bounded HTTP response captured by the scanner.</summary>
public sealed record FetchedResponse(
    Uri Uri,
    int StatusCode,
    string ReasonPhrase,
    IReadOnlyDictionary<string, string> Headers,
    string BodyExcerpt,
    long BodySize,
    string RedactedRequestHeaders,
    string HttpVersion)
{
    public string StatusLine => $"HTTP/{HttpVersion} {StatusCode} {ReasonPhrase}".TrimEnd();
}

/// <summary>
/// GET-only HTTP client that refuses to run without an explicit proxy. All target traffic
/// (including every redirect hop) uses the configured <c>HTTP_PROXY</c>/<c>HTTPS_PROXY</c>;
/// there is deliberately no direct-connect fallback.
/// </summary>
public sealed class HttpFetcher : IDisposable
{
    public const int MaxBodyBytes = 256 * 1024;
    public const int MaxExcerptCharacters = 8 * 1024;
    public const int MaxRedirects = 5;

    private readonly HttpClient _client;
    private readonly string _proxy;

    public HttpFetcher(TimeSpan? timeout = null, string? proxy = null)
    {
        _proxy = proxy
            ?? Environment.GetEnvironmentVariable("HTTPS_PROXY")
            ?? Environment.GetEnvironmentVariable("HTTP_PROXY")
            ?? Environment.GetEnvironmentVariable("ALL_PROXY")
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_proxy))
        {
            throw new ScannerException(
                "A proxy is required: set HTTP_PROXY/HTTPS_PROXY so target traffic cannot bypass the egress boundary.");
        }

        var handler = new HttpClientHandler
        {
            Proxy = new WebProxy(_proxy),
            UseProxy = true,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None
        };
        _client = new HttpClient(handler)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(20)
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Trex-WebScanner/1.0");
    }

    public string ProxyDisplay => _proxy;

    /// <summary>GETs one URI and follows at most <see cref="MaxRedirects"/> same-origin hops.</summary>
    public async Task<IReadOnlyList<FetchedResponse>> GetFollowingSameOriginRedirectsAsync(
        Uri start,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (start.Scheme is not ("http" or "https"))
        {
            throw new ScannerException("Only http and https targets are supported.");
        }

        var responses = new List<FetchedResponse>();
        var current = start;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            var response = await GetAsync(current, cancellationToken).ConfigureAwait(false);
            responses.Add(response);
            if (response.StatusCode is not (301 or 302 or 303 or 307 or 308))
            {
                return responses;
            }

            if (!response.Headers.TryGetValue("Location", out var location)
                || !Uri.TryCreate(current, location, out var next)
                || next.Scheme is not ("http" or "https")
                || !string.Equals(next.Host, start.Host, StringComparison.OrdinalIgnoreCase)
                || next.Port != start.Port)
            {
                // Never follow a redirect that leaves the authorized target origin.
                return responses;
            }

            current = next;
        }

        return responses;
    }

    public async Task<FetchedResponse> GetAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.Scheme is not ("http" or "https"))
        {
            throw new ScannerException("Only http and https targets are supported.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,text/plain;q=0.8,*/*;q=0.1");

        using var response = await _client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in response.Headers)
        {
            headers[header.Key] = Redact(header.Key, string.Join(", ", header.Value));
        }

        foreach (var header in response.Content.Headers)
        {
            headers[header.Key] = Redact(header.Key, string.Join(", ", header.Value));
        }

        var (body, size) = await ReadBoundedAsync(response.Content, cancellationToken)
            .ConfigureAwait(false);

        return new FetchedResponse(
            uri,
            (int)response.StatusCode,
            response.ReasonPhrase ?? string.Empty,
            headers,
            body,
            size,
            "GET (no credentials)",
            response.Version.ToString());
    }

    public void Dispose() => _client.Dispose();

    /// <summary>
    /// Removes credential material from header values while keeping structural attributes.
    /// </summary>
    public static string Redact(string headerName, string value)
    {
        if (string.Equals(headerName, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
        {
            return RedactSetCookie(value);
        }

        return headerName is "Authorization" or "Cookie" or "X-Api-Key"
            ? "[redacted]"
            : value;
    }

    private static string RedactSetCookie(string value)
    {
        var parts = value.Split(';');
        var nameValue = parts[0];
        var separator = nameValue.IndexOf('=');
        var name = separator < 0 ? "cookie" : nameValue[..separator].Trim();
        var attributes = parts.Skip(1).Select(part => part.Trim()).Where(part => part.Length > 0);
        return string.Join("; ", [name + "=[redacted]", .. attributes]);
    }

    private static async Task<(string Excerpt, long Size)> ReadBoundedAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using var stream = await content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        var buffer = new byte[16 * 1024];
        var builder = new StringBuilder();
        long total = 0;
        while (total < MaxBodyBytes)
        {
            var read = await stream
                .ReadAsync(
                    buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaxBodyBytes - total)),
                    cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (builder.Length < MaxExcerptCharacters)
            {
                var take = Math.Min(read, MaxExcerptCharacters - builder.Length);
                builder.Append(Encoding.UTF8.GetString(buffer, 0, take));
            }
        }

        return (builder.ToString(), total);
    }
}