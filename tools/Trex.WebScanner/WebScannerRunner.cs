using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Trex.WebScanner;

/// <summary>
/// Dispatches the three non-destructive web assessment tools. Every network call is GET-only,
/// bounded, same-origin, and routed through the injected proxy-backed fetcher.
/// </summary>
public static partial class WebScannerRunner
{
    public const string HttpInspectTool = "web.http_inspect";
    public const string CrawlLinksTool = "web.crawl_links";
    public const string PassiveChecksTool = "web.passive_checks";
    public const int MaxCrawlPages = 25;
    public const int MaxCrawlDepth = 2;

    public static async Task<ScannerOutput> RunAsync(
        string toolName,
        JsonElement arguments,
        HttpFetcher? fetcher = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);

        if (string.Equals(toolName, PassiveChecksTool, StringComparison.Ordinal))
        {
            return RunPassiveChecks(arguments);
        }

        using var owned = fetcher is null ? new HttpFetcher() : null;
        var http = fetcher ?? owned!;
        return toolName switch
        {
            HttpInspectTool => await InspectAsync(arguments, http, cancellationToken)
                .ConfigureAwait(false),
            CrawlLinksTool => await CrawlAsync(arguments, http, cancellationToken)
                .ConfigureAwait(false),
            _ => throw new ScannerException($"Unknown scanner tool '{toolName}'.")
        };
    }

    private static async Task<ScannerOutput> InspectAsync(
        JsonElement arguments,
        HttpFetcher http,
        CancellationToken cancellationToken)
    {
        var target = ScannerTarget.Parse(arguments);
        var responses = await http
            .GetFollowingSameOriginRedirectsAsync(target.StartUri, cancellationToken)
            .ConfigureAwait(false);

        var flows = responses.Select(WebAssessmentChecks.ToFlow).ToList();
        var observations = new List<ScannerObservation>();
        var findings = new List<CandidateFinding>();
        foreach (var response in responses)
        {
            var (responseObservations, responseFindings) =
                WebAssessmentChecks.Inspect(response, target);
            observations.AddRange(responseObservations);
            findings.AddRange(responseFindings);
        }

        return new ScannerOutput(flows, Dedupe(observations), findings, []);
    }

    private static async Task<ScannerOutput> CrawlAsync(
        JsonElement arguments,
        HttpFetcher http,
        CancellationToken cancellationToken)
    {
        var target = ScannerTarget.Parse(arguments);
        var maxPages = ReadBoundedInt(arguments, "maxPages", MaxCrawlPages, 1, MaxCrawlPages);
        var maxDepth = ReadBoundedInt(arguments, "maxDepth", MaxCrawlDepth, 0, MaxCrawlDepth);

        var queue = new Queue<(Uri Uri, int Depth)>();
        queue.Enqueue((target.StartUri, 0));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Normalize(target.StartUri)
        };
        var flows = new List<ScannerFlow>();
        var observations = new List<ScannerObservation>();
        var findings = new List<CandidateFinding>();
        var discovered = new List<DiscoveredEndpoint>();

        while (queue.Count > 0 && flows.Count < maxPages)
        {
            var (uri, depth) = queue.Dequeue();
            var response = await http.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            flows.Add(WebAssessmentChecks.ToFlow(response));

            var (responseObservations, responseFindings) =
                WebAssessmentChecks.Inspect(response, target);
            observations.AddRange(responseObservations);
            findings.AddRange(responseFindings);

            if (depth >= maxDepth)
            {
                continue;
            }

            foreach (var (link, tag) in ExtractLinks(response.BodyExcerpt))
            {
                if (!Uri.TryCreate(uri, link, out var next)
                    || next.Scheme is not ("http" or "https")
                    || !string.Equals(next.Host, target.Host, StringComparison.OrdinalIgnoreCase)
                    || next.Port != target.Port)
                {
                    continue;
                }

                var normalized = Normalize(next);
                if (!seen.Add(normalized))
                {
                    continue;
                }

                discovered.Add(new DiscoveredEndpoint(normalized, "GET", tag));
                queue.Enqueue((next, depth + 1));
            }

            if (queue.Count > 0 && flows.Count < maxPages)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return new ScannerOutput(
            flows,
            Dedupe(observations),
            DedupeFindings(findings),
            discovered);
    }

    private static ScannerOutput RunPassiveChecks(JsonElement arguments)
    {
        var target = ScannerTarget.Parse(arguments);
        var responses = new List<CapturedResponse>();
        if (arguments.TryGetProperty("responses", out var array)
            && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var headers = new List<HeaderPair>();
                if (item.TryGetProperty("headers", out var headerArray)
                    && headerArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var header in headerArray.EnumerateArray())
                    {
                        var name = header.TryGetProperty("name", out var nameElement)
                            ? nameElement.GetString()
                            : null;
                        var value = header.TryGetProperty("value", out var valueElement)
                            ? valueElement.GetString()
                            : null;
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            headers.Add(new HeaderPair(name, value ?? string.Empty));
                        }
                    }
                }

                responses.Add(new CapturedResponse(
                    item.TryGetProperty("url", out var url) ? url.GetString() : null,
                    item.TryGetProperty("statusLine", out var statusLine) ? statusLine.GetString() : null,
                    headers,
                    item.TryGetProperty("body", out var body) ? body.GetString() : null));
            }
        }

        var (observations, findings) =
            WebAssessmentChecks.Passive(target.Host, target.Port, responses);
        return new ScannerOutput([], Dedupe(observations), DedupeFindings(findings), []);
    }

    private static IEnumerable<(string Link, string Tag)> ExtractLinks(string html)
    {
        foreach (Match match in LinkPattern().Matches(html))
        {
            var link = match.Groups["url"].Value.Trim();
            if (link.Length == 0
                || link.StartsWith('#')
                || link.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                || link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || link.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
                || link.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            yield return (link, match.Groups["tag"].Value.ToLowerInvariant());
        }
    }

    private static bool IsSameOrigin(Uri candidate, ScannerTarget target) =>
        candidate.Scheme is ("http" or "https")
        && string.Equals(candidate.Host, target.Host, StringComparison.OrdinalIgnoreCase)
        && candidate.Port == target.Port;

    private static string Normalize(Uri uri)
    {
        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        return builder.Uri.ToString();
    }

    private static int ReadBoundedInt(
        JsonElement arguments,
        string name,
        int fallback,
        int minimum,
        int maximum)
    {
        if (!arguments.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        if (!value.TryGetInt32(out var parsed))
        {
            throw new ScannerException($"Argument '{name}' must be an integer.");
        }

        return Math.Clamp(parsed, minimum, maximum);
    }

    private static ScannerObservation[] Dedupe(IEnumerable<ScannerObservation> items) =>
        items.Distinct().ToArray();

    private static CandidateFinding[] DedupeFindings(
        IEnumerable<CandidateFinding> items) =>
        items.Distinct().ToArray();

    [GeneratedRegex(
        """(?<tag>href|src|action)\s*=\s*["'](?<url>[^"'#]+)["']""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinkPattern();
}