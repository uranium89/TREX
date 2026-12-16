using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.DependencyInjection;

using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Application.Audit;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Identity;
using Trex.Application.Retention;
using Trex.Application.Scope;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Infrastructure.Observability;

namespace Trex.Api.Evidence;

public static class TrafficEndpoints
{
    private const int MaxBatchSize = 50;
    private const int MaxBodyBytes = 256 * 1024;
    private const int PreviewLength = 4096;

    private static readonly HashSet<string> SensitiveHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "authorization",
        "proxy-authorization",
        "cookie",
        "set-cookie",
        "x-api-key",
        "x-auth-token"
    };

    public static void MapTrafficEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/traffic").AddEndpointFilter<ActorEndpointFilter>();

        group.MapGet("/", SearchAsync);
        group.MapGet("/status", StatusAsync);
        group.MapGet("/{flowId:guid}", GetAsync);
        group.MapPost("/ingest", IngestAsync);
        group.MapPost("/link-finding", LinkAsync);
        group.MapDelete("/", DeleteByHostAsync);
        group.MapDelete("/purge", PurgeAsync);
    }

    private static async Task<IResult> SearchAsync(
        Guid? engagementId,
        string? host,
        string? method,
        string? path,
        string? bodyKeyword,
        int? status,
        string? statusClass,
        long? minBytes,
        long? maxBytes,
        int? page,
        int? pageSize,
        HttpContext http,
        ITrafficFlowRepository flows,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var result = await flows.SearchAsync(
            caller.TenantId,
            new TrafficFlowQuery(
                engagementId,
                host,
                method,
                path,
                bodyKeyword,
                status,
                statusClass,
                minBytes,
                maxBytes,
                page ?? 1,
                pageSize ?? 50),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
    }

    private static async Task<IResult> StatusAsync(
        HttpContext http,
        ITrafficFlowRepository flows,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var total = await flows.CountAsync(caller.TenantId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new TrafficStatusView(
            configuration.GetValue("Traffic:RecordingEnabled", false),
            configuration.GetValue("Traffic:ProxyPort", 0),
            total));
    }

    private static async Task<IResult> GetAsync(
        Guid flowId,
        bool? raw,
        HttpContext http,
        ITrafficFlowRepository flows,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var flow = await flows.FindAsync(caller.TenantId, flowId, cancellationToken)
            .ConfigureAwait(false);
        if (flow is null)
        {
            return Results.NotFound();
        }

        var revealRaw = raw == true;
        if (revealRaw)
        {
            if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user
                || !user.Has(Capability.ReadRawEvidence))
            {
                return Results.Problem(
                    title: "Raw evidence access requires an authenticated ReadRawEvidence capability.",
                    statusCode: StatusCodes.Status403Forbidden);
            }

            await audit.AppendAsync(
                new AuditEntryDraft
                {
                    TenantId = caller.TenantId,
                    EngagementId = flow.EngagementId.ToString("D"),
                    ActorId = user.Subject,
                    ActorCategory = AuditActorCategory.Human,
                    Action = "traffic.raw.revealed",
                    OccurredAtUtc = DateTimeOffset.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    Outcome = AuditOutcome.Allowed,
                    Reason = $"Operator revealed the retained traffic view for flow {flowId:D}."
                },
                cancellationToken).ConfigureAwait(false);
        }

        return Results.Ok(new TrafficDetailView(
            flow,
            revealRaw,
            flow.RedactedRequestHeaders,
            flow.RedactedRequestBodyPreview,
            flow.RedactedResponseHeaders,
            flow.RedactedResponseBodyPreview));
    }

    private static async Task<IResult> IngestAsync(
        TrafficIngestRequest request,
        HttpContext http,
        ITrafficFlowRepository flows,
        ScopeEvaluator scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireCapability(http, Capability.RunEngagement) is { } capabilityDenied)
        {
            return capabilityDenied;
        }

        var caller = ApiCaller.From(http);

        if (request.Flows.Count is < 1 or > MaxBatchSize)
        {
            return Results.Problem(
                title: $"A batch must contain between 1 and {MaxBatchSize} flows.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var accepted = new List<RecordedHttpFlow>();
        var denied = new List<string>();
        foreach (var entry in request.Flows)
        {
            if (!TryValidate(entry, out var url, out var problem))
            {
                return Results.Problem(title: problem, statusCode: StatusCodes.Status400BadRequest);
            }

            var decision = await scope.EvaluateAsync(
                caller.TenantId,
                request.EngagementId,
                entry.Host,
                entry.Port,
                caller.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken).ConfigureAwait(false);
            if (!decision.IsAllowed)
            {
                denied.Add($"{entry.Host}:{entry.Port}: {decision.Reason}");
                continue;
            }

            accepted.Add(ToFlow(caller.TenantId, request.EngagementId, entry, url));
        }

        if (denied.Count > 0)
        {
            return Results.Problem(
                title: "One or more flows were outside the approved scope.",
                detail: string.Join(" | ", denied),
                statusCode: StatusCodes.Status403Forbidden);
        }

        await flows.AddRangeAsync(accepted, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { accepted = accepted.Count });
    }

    private static async Task<IResult> LinkAsync(
        LinkTrafficToFindingRequest request,
        HttpContext http,
        IServiceProvider services,
        ITrafficFlowRepository flows,
        FindingService findings,
        CancellationToken cancellationToken)
    {
        if (services.GetService<EvidenceCaptureService>() is not { } evidence)
        {
            return Results.Problem(
                title: "The evidence pipeline is not configured for this deployment.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (RequireCapability(http, Capability.VerifyFindings) is { } capabilityDenied)
        {
            return capabilityDenied;
        }

        var caller = ApiCaller.From(http);
        var selected = await flows.ListAsync(caller.TenantId, request.FlowIds, cancellationToken)
            .ConfigureAwait(false);
        if (selected.Count != request.FlowIds.Distinct().Count() || selected.Count == 0)
        {
            return Results.NotFound();
        }

        var engagementId = selected[0].EngagementId;
        if (selected.Any(flow => flow.EngagementId != engagementId))
        {
            return Results.Problem(
                title: "All linked flows must belong to the same engagement.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var finding = await findings.GetAsync(caller.TenantId, request.FindingId, cancellationToken)
            .ConfigureAwait(false);
        if (finding is null || finding.EngagementId != engagementId)
        {
            return Results.NotFound();
        }

        var flow = selected[0];
        var quote = string.IsNullOrWhiteSpace(request.Quote)
            ? flow.RedactedResponseBodyPreview
            : request.Quote.Trim();
        if (quote.Length < 8)
        {
            return Results.Problem(
                title: "A quote of at least 8 characters is required to link traffic to a finding.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var outcome = await evidence.CaptureAsync(
            new EvidenceCaptureInput(
                caller.TenantId,
                engagementId,
                "traffic-inspector",
                Guid.Parse("5e551000-0000-0000-0000-000000000054"),
                "traffic.link",
                1,
                "traffic.link",
                Guid.NewGuid().ToString("N"),
                flow.Host,
                443,
                flow.RedactedRequestBodyPreview,
                flow.RedactedResponseBodyPreview,
                string.IsNullOrWhiteSpace(flow.ContentType) ? "text/plain" : flow.ContentType,
                flow.StatusCode >= 400),
            cancellationToken).ConfigureAwait(false);
        if (!outcome.Complete)
        {
            return Results.Problem(
                title: "Traffic evidence could not be captured completely.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Manually ingested traffic is caller-supplied text: it is stored as labelled
        // evidence, but it never verifies a finding. Verification goes through
        // POST /findings/{id}/verify with dispatcher-captured evidence.
        foreach (var item in selected)
        {
            await flows.SaveAsync(
                item with { EvidenceId = outcome.EvidenceId },
                cancellationToken).ConfigureAwait(false);
        }

        return Results.Ok(new
        {
            evidenceId = outcome.EvidenceId,
            findingId = finding.Id,
            linkedFlows = selected.Count,
            verified = false,
            note = "Manually ingested traffic is linked as context only and cannot verify a finding."
        });
    }

    private static async Task<IResult> DeleteByHostAsync(
        string host,
        HttpContext http,
        IServiceProvider services,
        ITrafficFlowRepository flows,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (RequireCapability(http, Capability.ManageEngagements) is { } capabilityDenied)
        {
            return capabilityDenied;
        }

        var caller = ApiCaller.From(http);
        if (services.GetService<IRetentionStore>() is not { } retention)
        {
            return Results.Problem(
                title: "The retention store is unavailable; refusing to delete traffic.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (await HasActiveHoldAsync(retention, flows, caller.TenantId, host, cancellationToken)
            .ConfigureAwait(false))
        {
            return Results.Problem(
                title: "An active legal hold covers one or more matching flows.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var deleted = await flows.DeleteByHostAsync(caller.TenantId, host, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new { deleted });
    }

    private static async Task<IResult> PurgeAsync(
        HttpContext http,
        IServiceProvider services,
        ITrafficFlowRepository flows,
        CancellationToken cancellationToken)
    {
        if (RequireCapability(http, Capability.ManageEngagements) is { } capabilityDenied)
        {
            return capabilityDenied;
        }

        var caller = ApiCaller.From(http);
        if (services.GetService<IRetentionStore>() is not { } retention)
        {
            return Results.Problem(
                title: "The retention store is unavailable; refusing to purge traffic.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (await HasActiveHoldAsync(retention, flows, caller.TenantId, host: null, cancellationToken)
            .ConfigureAwait(false))
        {
            return Results.Problem(
                title: "An active legal hold blocks purging traffic flows.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var deleted = await flows.PurgeAsync(caller.TenantId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new { deleted });
    }

    /// <summary>
    /// Checks every flow (not just the first page) against active holds: a held engagement
    /// always blocks deletion of its traffic.
    /// </summary>
    private static async Task<bool> HasActiveHoldAsync(
        IRetentionStore retention,
        ITrafficFlowRepository flows,
        string tenantId,
        string? host,
        CancellationToken cancellationToken)
    {
        var holds = await retention.ListHoldsAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);
        var active = holds.Where(hold => hold.IsActive).ToArray();
        if (active.Length == 0)
        {
            return false;
        }

        var engagementIds = await flows.ListEngagementIdsAsync(tenantId, host, cancellationToken)
            .ConfigureAwait(false);
        return active.Any(hold => engagementIds.Any(hold.Covers));
    }

    private static IResult? RequireCapability(HttpContext http, Capability capability)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            // The development header fallback has no role model; ActorEndpointFilter already
            // established a caller and the fallback is never enabled on an exposed deployment.
            return null;
        }

        return user.Has(capability)
            ? null
            : Results.Problem(
                title: "The caller lacks the required capability.",
                detail: $"The {capability} capability is required for this action.",
                statusCode: StatusCodes.Status403Forbidden);
    }

    private static bool TryValidate(
        TrafficIngestEntry entry,
        out Uri url,
        out string problem)
    {
        problem = string.Empty;
        url = null!;
        if (!Uri.TryCreate(entry.Url, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            problem = "Every flow URL must be an absolute http(s) URL.";
            return false;
        }

        if (!string.Equals(parsed.Host, entry.Host, StringComparison.OrdinalIgnoreCase))
        {
            problem = "Flow host must match the URL host.";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(entry.RequestBody ?? string.Empty) > MaxBodyBytes
            || Encoding.UTF8.GetByteCount(entry.ResponseBody ?? string.Empty) > MaxBodyBytes)
        {
            problem = "A request or response body exceeds the 256 KiB ingest limit.";
            return false;
        }

        url = parsed;
        return true;
    }

    private static RecordedHttpFlow ToFlow(
        string tenantId,
        Guid engagementId,
        TrafficIngestEntry entry,
        Uri url)
    {
        var requestBody = Preview(entry.RequestBody, entry.RequestHeaders, "request");
        var responseBody = Preview(entry.ResponseBody, entry.ResponseHeaders, "response");
        var requestHeaders = RedactHeaders(entry.RequestHeaders);
        var responseHeaders = RedactHeaders(entry.ResponseHeaders);
        var hash = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(requestHeaders + "\n" + requestBody + "\n"
                + responseHeaders + "\n" + responseBody)));
        return new RecordedHttpFlow(
            Guid.NewGuid(),
            tenantId,
            engagementId,
            string.IsNullOrWhiteSpace(entry.Source) ? "BrowserExtension" : entry.Source.Trim(),
            entry.TimestampUtc ?? DateTimeOffset.UtcNow,
            entry.Host.Trim(),
            entry.Method.Trim().ToUpperInvariant(),
            url.ToString(),
            url.AbsolutePath,
            entry.StatusCode,
            entry.ContentType?.Trim() ?? string.Empty,
            entry.ResponseSizeBytes,
            requestHeaders,
            requestBody,
            responseHeaders,
            responseBody,
            null,
            hash);
    }

    private static string RedactHeaders(IReadOnlyDictionary<string, string> headers)
    {
        if (headers.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var (name, value) in headers)
        {
            var redacted = SensitiveHeaders.Contains(name)
                ? SensitiveDataRedactor.RedactedValue
                : SensitiveDataRedactor.Redact(value) ?? string.Empty;
            builder.Append(name).Append(": ").AppendLine(redacted);
        }

        return builder.ToString();
    }

    private static string Preview(
        string? body,
        IReadOnlyDictionary<string, string> headers,
        string direction)
    {
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        var contentType = headers.FirstOrDefault(header =>
            string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)).Value;
        if (!string.IsNullOrWhiteSpace(contentType)
            && !(contentType.Contains("text/", StringComparison.OrdinalIgnoreCase)
                || contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
                || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
                || contentType.Contains("javascript", StringComparison.OrdinalIgnoreCase)
                || contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)))
        {
            return $"[binary {direction} body omitted; contentType={contentType}]";
        }

        var redacted = SensitiveDataRedactor.RedactBody(body) ?? string.Empty;
        return redacted.Length <= PreviewLength ? redacted : redacted[..PreviewLength];
    }
}