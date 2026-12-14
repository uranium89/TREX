using System.Text.RegularExpressions;

namespace Trex.WebScanner;

/// <summary>
/// Non-destructive response analysis: security headers, cookie attributes, banner
/// disclosure, mixed content, directory listings, verbose errors, and clickjacking
/// indicators. Never issues a request and never emits an exploit payload.
/// </summary>
public static partial class WebAssessmentChecks
{
    public static readonly string[] SecurityHeaders =
    [
        "Strict-Transport-Security",
        "Content-Security-Policy",
        "X-Content-Type-Options",
        "X-Frame-Options",
        "Referrer-Policy",
        "Permissions-Policy"
    ];

    public static (IReadOnlyList<ScannerObservation> Observations, IReadOnlyList<CandidateFinding> Findings)
        Inspect(FetchedResponse response, ScannerTarget target)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(target);

        var observations = new List<ScannerObservation>();
        var findings = new List<CandidateFinding>();
        var host = target.Host;
        var port = target.Port;

        foreach (var header in SecurityHeaders)
        {
            if (response.Headers.TryGetValue(header, out var value))
            {
                observations.Add(new ScannerObservation("header", header, $"present: {value}"));
                continue;
            }

            observations.Add(new ScannerObservation("header", header, "missing"));
            if (header == "Strict-Transport-Security" && response.Uri.Scheme != "https")
            {
                // HSTS is only meaningful on an HTTPS response.
                continue;
            }

            var (title, severity) = header switch
            {
                "Strict-Transport-Security" => ("Missing HSTS Header", "medium"),
                "Content-Security-Policy" => ("Missing Content-Security-Policy", "medium"),
                "X-Content-Type-Options" => ("Missing X-Content-Type-Options", "low"),
                "X-Frame-Options" => ("Missing Anti-Clickjacking Header", "low"),
                "Referrer-Policy" => ("Missing Referrer-Policy", "low"),
                _ => ("Missing Permissions-Policy", "info")
            };
            findings.Add(new CandidateFinding(
                title,
                severity,
                host,
                port,
                $"The response for {response.Uri} does not include the {header} header.",
                response.StatusLine));
        }

        foreach (var (name, value) in response.Headers)
        {
            if (!string.Equals(name, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var attributes = value.Split(';').Select(part => part.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var quote = $"Set-Cookie: {value}";
            if (!attributes.Contains("HttpOnly"))
            {
                findings.Add(new CandidateFinding(
                    "Cookie Missing HttpOnly Flag",
                    "medium",
                    host,
                    port,
                    "A cookie is readable from JavaScript because HttpOnly is not set.",
                    quote));
            }

            if (!attributes.Contains("Secure"))
            {
                findings.Add(new CandidateFinding(
                    "Cookie Missing Secure Flag",
                    "medium",
                    host,
                    port,
                    "A cookie may be sent over plaintext HTTP because Secure is not set.",
                    quote));
            }

            if (!attributes.Any(item => item.StartsWith("SameSite", StringComparison.OrdinalIgnoreCase)))
            {
                observations.Add(new ScannerObservation("cookie", "SameSite", "missing"));
            }
        }

        if (response.Headers.TryGetValue("Server", out var server))
        {
            observations.Add(new ScannerObservation("banner", "Server", server));
            findings.Add(new CandidateFinding(
                "Server Version Disclosure",
                "low",
                host,
                port,
                "The response advertises server software that may help an attacker fingerprint the stack.",
                $"Server: {server}"));
        }

        if (response.Headers.TryGetValue("X-Powered-By", out var poweredBy))
        {
            observations.Add(new ScannerObservation("banner", "X-Powered-By", poweredBy));
        }

        if (response.Uri.Scheme == "https")
        {
            observations.Add(new ScannerObservation("tls", "scheme", "https"));
        }

        return (observations, findings);
    }

    /// <summary>Passive-only checks over already captured responses.</summary>
    public static (IReadOnlyList<ScannerObservation> Observations, IReadOnlyList<CandidateFinding> Findings)
        Passive(string host, int port, IReadOnlyList<CapturedResponse> responses)
    {
        ArgumentNullException.ThrowIfNull(responses);
        var observations = new List<ScannerObservation>();
        var findings = new List<CandidateFinding>();

        foreach (var response in responses)
        {
            var head = (response.StatusLine ?? "HTTP/1.1 200 OK")
                + "\r\n"
                + string.Join(
                    "\r\n",
                    response.Headers.Select(item => $"{item.Name}: {item.Value}"))
                + "\r\n";
            var https = response.Url?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;

            if (https
                && MixedContentPattern().IsMatch(response.Body ?? string.Empty))
            {
                var match = MixedContentPattern().Match(response.Body!);
                findings.Add(new CandidateFinding(
                    "Mixed Content",
                    "medium",
                    host,
                    port,
                    "An HTTPS page references an insecure http:// resource.",
                    match.Value));
            }

            if (DirectoryListingPattern().IsMatch(response.Body ?? string.Empty))
            {
                var match = DirectoryListingPattern().Match(response.Body!);
                observations.Add(new ScannerObservation("body", "directory-listing", match.Value));
                findings.Add(new CandidateFinding(
                    "Directory Listing Enabled",
                    "low",
                    host,
                    port,
                    "The server appears to render a directory index.",
                    match.Value));
            }

            if (StackTracePattern().IsMatch(response.Body ?? string.Empty))
            {
                var match = StackTracePattern().Match(response.Body!);
                findings.Add(new CandidateFinding(
                    "Verbose Error Stack Trace",
                    "medium",
                    host,
                    port,
                    "The response exposes internal stack details.",
                    match.Value));
            }

            if (!response.Headers.Any(
                    item => string.Equals(item.Name, "X-Frame-Options", StringComparison.OrdinalIgnoreCase))
                && (response.Body?.Contains("<html", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                findings.Add(new CandidateFinding(
                    "Missing Anti-Clickjacking Header",
                    "low",
                    host,
                    port,
                    "An HTML response has no X-Frame-Options header.",
                    head.Split("\r\n")[0]));
            }

            if (!response.Headers.Any(
                    item => string.Equals(item.Name, "Content-Security-Policy", StringComparison.OrdinalIgnoreCase)))
            {
                observations.Add(new ScannerObservation("header", "Content-Security-Policy", "missing"));
            }
        }

        return (observations, findings);
    }

    public static ScannerFlow ToFlow(FetchedResponse response) => new(
        "GET",
        response.Uri.ToString(),
        response.Uri.Host,
        response.Uri.Port,
        response.StatusLine,
        response.StatusCode,
        response.Headers.TryGetValue("Content-Type", out var contentType) ? contentType : string.Empty,
        response.BodySize,
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Accept"] = "text/html,application/xhtml+xml,text/plain;q=0.8,*/*;q=0.1",
            ["User-Agent"] = "Trex-WebScanner/1.0"
        },
        response.Headers,
        response.StatusLine + "\r\n"
            + string.Join("\r\n", response.Headers.Select(item => $"{item.Key}: {item.Value}"))
            + "\r\n",
        response.BodyExcerpt);

    [GeneratedRegex(
        """(?:src|href)\s*=\s*["']http://[^"']+["']""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MixedContentPattern();

    [GeneratedRegex(
        """<title>\s*Index of\s*/[^<]*</title>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DirectoryListingPattern();

    [GeneratedRegex(
        """(?:\bat\s+[A-Za-z0-9_.]+\.[A-Za-z0-9_]+\([^\r\n]*\)|Exception:\s*[^\r\n]+|\bSystem\.[A-Za-z0-9_.]+Exception\b)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex StackTracePattern();
}

/// <summary>A response supplied to <c>web.passive_checks</c> by an upstream capture.</summary>
public sealed record CapturedResponse(
    string? Url,
    string? StatusLine,
    IReadOnlyList<HeaderPair> Headers,
    string? Body);

public sealed record HeaderPair(string Name, string Value);