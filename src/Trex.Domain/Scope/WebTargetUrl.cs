using System.Globalization;

namespace Trex.Domain.Scope;

/// <summary>
/// A deterministic http/https assessment target URL. Parsing is intentionally strict: the value
/// is the single source for engagement scope staging, so ambiguous URLs (credentials, fragments,
/// wildcards, non-HTTP schemes) are rejected rather than guessed at. Query strings are not
/// retained because they can carry credentials or session material that must never be persisted.
/// </summary>
public sealed record WebTargetUrl
{
    public const int MaxLength = 2048;

    private WebTargetUrl(
        string scheme,
        string host,
        int port,
        string basePath,
        string normalizedOrigin,
        string normalizedUrl)
    {
        Scheme = scheme;
        Host = host;
        Port = port;
        BasePath = basePath;
        NormalizedOrigin = normalizedOrigin;
        NormalizedUrl = normalizedUrl;
    }

    public string Scheme { get; }

    public string Host { get; }

    public int Port { get; }

    public string BasePath { get; }

    public string NormalizedOrigin { get; }

    public string NormalizedUrl { get; }

    public bool IsSecure => string.Equals(Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);

    public static WebTargetUrl Parse(string rawUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawUrl, nameof(rawUrl));

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > MaxLength)
        {
            throw new ArgumentException(
                $"The target URL must be at most {MaxLength} characters.", nameof(rawUrl));
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException("The target URL must be an absolute URL.", nameof(rawUrl));
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Only http and https target URLs are supported.", nameof(rawUrl));
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException(
                "Target URLs must not contain credentials.", nameof(rawUrl));
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException(
                "Target URLs must not contain a fragment.", nameof(rawUrl));
        }

        var rawHost = uri.Host.Trim('[', ']');
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            throw new ArgumentException("The target URL must include a host.", nameof(rawUrl));
        }

        if (rawHost.Contains('*', StringComparison.Ordinal)
            || rawHost.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Wildcards and CIDR ranges are not valid target hosts.", nameof(rawUrl));
        }

        // Reject raw unicode/IDN input instead of silently transcoding it: scope rules are
        // ASCII-only and homograph forms must not resolve to a different allowlist entry.
        if (!rawHost.All(char.IsAscii))
        {
            throw new ArgumentException(
                "The target host must be ASCII (punycode) form.", nameof(rawUrl));
        }

        var hostRule = ScopeRule.Create(ScopeListKind.Allow, rawHost);
        if (hostRule.TargetType is not (ScopeTargetType.Domain or ScopeTargetType.IpAddress))
        {
            throw new ArgumentException(
                "The target host must be a concrete domain or IP address.", nameof(rawUrl));
        }

        var host = hostRule.Pattern;
        var scheme = uri.Scheme.ToLowerInvariant();
        var defaultPort = scheme == Uri.UriSchemeHttps ? 443 : 80;
        var port = uri.IsDefaultPort ? defaultPort : uri.Port;
        _ = PortRange.Create(port, port);

        var hostForUrl = hostRule.TargetType == ScopeTargetType.IpAddress
            && host.Contains(':', StringComparison.Ordinal)
                ? $"[{host}]"
                : host;
        var origin = port == defaultPort
            ? string.Create(CultureInfo.InvariantCulture, $"{scheme}://{hostForUrl}")
            : string.Create(CultureInfo.InvariantCulture, $"{scheme}://{hostForUrl}:{port}");

        var basePath = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;

        return new WebTargetUrl(scheme, host, port, basePath, origin, origin + basePath);
    }
}