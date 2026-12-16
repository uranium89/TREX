using System.Text;
using System.Text.Json;

using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Graph;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Findings;
using Trex.Domain.Graph;

namespace Trex.Application.Agent;

/// <summary>
/// Outcome of ingesting one scanner payload. Rejected payloads are untrusted input failures,
/// not authorization decisions: nothing is persisted when <see cref="Accepted"/> is false.
/// </summary>
public sealed record WebAssessmentIngestSummary(
    bool Accepted,
    string? RejectionReason,
    int FlowsPersisted,
    int EndpointsAdded,
    int FindingsProposed,
    int DuplicateFindings,
    int DeniedHosts);

/// <summary>
/// Converts bounded, structured <c>web.*</c> tool output into redacted traffic records,
/// graph assets, and <see cref="FindingStatus.Proposed"/> findings. Target-derived content is
/// untrusted: it is size/depth limited, every host is re-checked against the approved scope,
/// and a finding is never auto-verified here.
/// </summary>
public sealed class WebAssessmentResultIngestor
{
    public const int MaxOutputBytes = 1024 * 1024;
    public const int MaxDepth = 16;
    public const int MaxFlows = 50;
    public const int MaxEndpoints = 100;
    public const int MaxFindings = 50;
    public const int PreviewLength = 2000;
    public const string Source = "web-scanner";

    private static readonly HashSet<string> SensitiveHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "authorization",
        "cookie",
        "set-cookie",
        "x-api-key"
    };

    private const string DefaultCvssVector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:L/VI:N/VA:N/SC:N/SI:N/SA:N";

    private readonly ITrafficFlowRepository _traffic;
    private readonly IGraphRepository _graph;
    private readonly FindingService _findings;
    private readonly ScopeEvaluator _scope;
    private readonly IClock _clock;

    public WebAssessmentResultIngestor(
        ITrafficFlowRepository traffic,
        IGraphRepository graph,
        FindingService findings,
        ScopeEvaluator scope,
        IClock clock)
    {
        _traffic = traffic ?? throw new ArgumentNullException(nameof(traffic));
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<WebAssessmentIngestSummary> IngestAsync(
        string tenantId,
        Guid engagementId,
        string toolName,
        ToolExecutionResult result,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(actor);

        if (!toolName.StartsWith("web.", StringComparison.Ordinal)
            || result.IsError
            || string.IsNullOrWhiteSpace(result.Output))
        {
            return Rejected("The tool output is not an ingestable web assessment result.");
        }

        if (Encoding.UTF8.GetByteCount(result.Output) > MaxOutputBytes)
        {
            return Rejected($"The tool output exceeds the {MaxOutputBytes}-byte ingest limit.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                result.Output,
                new JsonDocumentOptions { MaxDepth = MaxDepth });
        }
        catch (JsonException)
        {
            return Rejected("The tool output is not valid bounded JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Rejected("The tool output must be a JSON object.");
            }

            var evidenceId = ParseEvidenceId(result.EvidenceReferences);
            var flowsPersisted = 0;
            var deniedHosts = 0;
            var now = _clock.UtcNow;

            foreach (var flow in ReadArray(root, "flows", MaxFlows))
            {
                var host = ReadString(flow, "host", 253);
                var port = ReadInt(flow, "port");
                var url = ReadString(flow, "url", 2048);
                if (host is null
                    || port is not (>= 1 and <= 65535)
                    || url is null
                    || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                    || parsed.Scheme is not ("http" or "https")
                    // The scope check below uses host/port; the stored URL must not point
                    // somewhere else.
                    || !string.Equals(parsed.Host, host, StringComparison.OrdinalIgnoreCase)
                    || parsed.Port != port.Value)
                {
                    continue;
                }

                var decision = await _scope
                    .EvaluateAsync(
                        tenantId,
                        engagementId,
                        host,
                        port.Value,
                        actor,
                        correlationId,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!decision.IsAllowed)
                {
                    deniedHosts++;
                    continue;
                }

                var requestHeaders = SerializeHeaders(ReadHeaders(flow, "requestHeaders"));
                var responseHeaders = SerializeHeaders(ReadHeaders(flow, "responseHeaders"));
                var body = Bound(AuditRedactor.Redact(ReadString(flow, "responseBodyExcerpt", 16_000)));
                var recorded = new RecordedHttpFlow(
                    Guid.NewGuid(),
                    tenantId,
                    engagementId,
                    Source,
                    now,
                    host,
                    ReadString(flow, "method", 16)?.ToUpperInvariant() ?? "GET",
                    url,
                    parsed.AbsolutePath,
                    ReadInt(flow, "statusCode") ?? 0,
                    ReadString(flow, "contentType", 200) ?? string.Empty,
                    ReadLong(flow, "responseSizeBytes") ?? body.Length,
                    requestHeaders,
                    string.Empty,
                    responseHeaders,
                    body,
                    evidenceId,
                    Hash(requestHeaders + "\n" + responseHeaders + "\n" + body));
                await _traffic.AddRangeAsync([recorded], cancellationToken).ConfigureAwait(false);
                flowsPersisted++;
            }

            var endpointsAdded = await IngestEndpointsAsync(
                tenantId, engagementId, root, now, cancellationToken).ConfigureAwait(false);

            var (findingsProposed, duplicateFindings, deniedCandidates) = await IngestFindingsAsync(
                tenantId,
                engagementId,
                root,
                toolName,
                result.EvidenceReferences,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);

            return new WebAssessmentIngestSummary(
                true,
                null,
                flowsPersisted,
                endpointsAdded,
                findingsProposed,
                duplicateFindings,
                deniedHosts + deniedCandidates);
        }
    }

    private async Task<int> IngestEndpointsAsync(
        string tenantId,
        Guid engagementId,
        JsonElement root,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var added = 0;
        foreach (var endpoint in ReadArray(root, "discoveredEndpoints", MaxEndpoints))
        {
            var url = ReadString(endpoint, "url", 2048);
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                || parsed.Scheme is not ("http" or "https"))
            {
                continue;
            }

            var hostType = System.Net.IPAddress.TryParse(parsed.Host, out _)
                ? AssetType.IpAddress
                : AssetType.Host;
            var hostAsset = await _graph
                .AddAssetAsync(
                    Asset.Create(
                        tenantId,
                        engagementId,
                        hostType,
                        parsed.Host,
                        Source,
                        $"endpoint:{parsed.AbsolutePath}",
                        now),
                    cancellationToken)
                .ConfigureAwait(false);
            var endpointAsset = await _graph
                .AddAssetAsync(
                    Asset.Create(
                        tenantId,
                        engagementId,
                        AssetType.Endpoint,
                        parsed.GetLeftPart(UriPartial.Path),
                        Source,
                        $"discovered:{ReadString(endpoint, "sourceTag", 100) ?? "link"}",
                        now),
                    cancellationToken)
                .ConfigureAwait(false);
            await _graph
                .AddAssetEdgeAsync(
                    AssetEdge.Create(
                        tenantId,
                        engagementId,
                        hostAsset.Id,
                        endpointAsset.Id,
                        AssetRelationship.Exposes,
                        $"intent:{Source}"),
                    cancellationToken)
                .ConfigureAwait(false);
            added++;
        }

        return added;
    }

    private async Task<(int Proposed, int Duplicates, int Denied)> IngestFindingsAsync(
        string tenantId,
        Guid engagementId,
        JsonElement root,
        string toolName,
        IReadOnlyList<string> evidenceReferences,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var candidates = ReadArray(root, "candidateFindings", MaxFindings).ToArray();
        if (candidates.Length == 0)
        {
            return (0, 0, 0);
        }

        var existing = await _findings
            .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var seen = existing
            .Select(finding => (finding.Title, finding.AffectedHost, finding.AffectedPort))
            .ToHashSet();
        var evidenceReference = evidenceReferences.Count > 0 ? evidenceReferences[0] : "none";

        var proposed = 0;
        var duplicates = 0;
        var denied = 0;
        foreach (var candidate in candidates)
        {
            var title = ReadString(candidate, "title", 300);
            var host = ReadString(candidate, "affectedHost", 253);
            var port = ReadInt(candidate, "affectedPort");
            if (title is null || host is null || port is not (>= 1 and <= 65535))
            {
                continue;
            }

            var candidateDecision = await _scope
                .EvaluateAsync(
                    tenantId,
                    engagementId,
                    host,
                    port.Value,
                    actor,
                    correlationId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!candidateDecision.IsAllowed)
            {
                denied++;
                continue;
            }

            if (!seen.Add((title, host, port.Value)))
            {
                duplicates++;
                continue;
            }

            var description = ReadString(candidate, "description", 2000) ?? "Scanner observation.";
            var quote = ReadString(candidate, "evidenceQuote", 4000) ?? string.Empty;
            var summary = Bound(
                $"{description} Evidence quote: {quote}");
            await _findings
                .CreateAsync(
                    new FindingDraft(
                        tenantId,
                        engagementId,
                        title,
                        summary,
                        DefaultCvssVector,
                        5.0m,
                        null,
                        host,
                        port.Value,
                        FindingSourceKind.ToolObservation,
                        $"tool:{toolName}:evidence:{evidenceReference}"),
                    actor,
                    correlationId,
                    cancellationToken)
                .ConfigureAwait(false);
            proposed++;
        }

        return (proposed, duplicates, denied);
    }

    private static Guid? ParseEvidenceId(IReadOnlyList<string> references)
    {
        if (references.Count == 0)
        {
            return null;
        }

        var value = references[0].Trim();
        var separator = value.LastIndexOf(':');
        if (separator >= 0)
        {
            value = value[(separator + 1)..];
        }

        return Guid.TryParse(value, out var id) ? id : null;
    }

    private static IEnumerable<JsonElement> ReadArray(JsonElement root, string name, int maximum)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return value.EnumerateArray().Take(maximum).Where(item => item.ValueKind == JsonValueKind.Object);
    }

    private static string? ReadString(JsonElement element, string name, int maximum)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        return string.IsNullOrEmpty(text)
            ? null
            : text.Length <= maximum ? text : text[..maximum];
    }

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : null;

    private static long? ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;

    private static Dictionary<string, string> ReadHeaders(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in value.EnumerateObject().Take(100))
        {
            if (header.Value.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var text = header.Value.GetString() ?? string.Empty;
            headers[header.Name] = text.Length <= 4000 ? text : text[..4000];
        }

        return headers;
    }

    private static string SerializeHeaders(Dictionary<string, string> headers)
    {
        if (headers.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var (name, value) in headers.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var safe = SensitiveHeaders.Contains(name)
                ? AuditRedactor.Redacted
                : AuditRedactor.Redact(value);
            builder.Append(name).Append(": ").AppendLine(safe);
        }

        return builder.ToString();
    }

    private static string Bound(string? value)
    {
        var text = value ?? string.Empty;
        return text.Length <= PreviewLength ? text : text[..PreviewLength];
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static WebAssessmentIngestSummary Rejected(string reason) =>
        new(false, reason, 0, 0, 0, 0, 0);
}