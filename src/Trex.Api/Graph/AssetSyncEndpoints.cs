using System.Net.Http.Json;

using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Application.Audit;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Application.Security;
using Trex.Domain.Governance;

namespace Trex.Api.Graph;

public static class AssetSyncEndpoints
{
    public static void MapAssetSyncEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/assets/sync").AddEndpointFilter<ActorEndpointFilter>();
        group.MapPost("/preview", PreviewAsync);
        group.MapPost("/import", ImportAsync);
        group.MapPost("/stage-roe", StageAsync);
        group.MapGet("/history", HistoryAsync);
    }

    private static async Task<IResult> PreviewAsync(
        AssetSyncPreviewRequest request,
        HttpContext http,
        IAssetSyncService sync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (DenyPreview(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var payload = request.Payload;
        if (!string.IsNullOrWhiteSpace(request.ConnectorUrl))
        {
            var (allowed, detail) = await OutboundUrlGuard.CheckAsync(
                request.ConnectorUrl, cancellationToken);
            if (!allowed)
            {
                return Results.Problem(
                    title: "Connector URL is not allowed.",
                    detail: detail,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                // Never follow redirects to a host the guard did not check.
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
                using var response = await client.GetAsync(request.ConnectorUrl, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return Results.Problem(
                        title: "Connector request failed.",
                        detail: $"Connector returned {(int)response.StatusCode}.",
                        statusCode: StatusCodes.Status502BadGateway);
                }

                payload = await response.Content.ReadAsStringAsync(cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                return Results.Problem(
                    title: "Connector request failed.",
                    detail: exception.Message,
                    statusCode: StatusCodes.Status502BadGateway);
            }
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            return Results.Problem(
                title: "Provide a JSON/CSV payload or a connector URL.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Results.Ok(await sync.PreviewAsync(caller.TenantId, payload, cancellationToken));
    }

    private static async Task<IResult> ImportAsync(
        AssetSyncImportRequest request,
        HttpContext http,
        IAssetSyncService sync,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(request);
        if (request.Items.Count == 0)
        {
            return Results.Problem(
                title: "Select at least one asset to import.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var caller = ApiCaller.From(http);
        return Results.Ok(await sync.ImportAsync(
            caller.TenantId,
            caller.Actor,
            request.Items,
            Guid.NewGuid().ToString("N"),
            cancellationToken));
    }

    private static async Task<IResult> StageAsync(
        AssetSyncStageRequest request,
        HttpContext http,
        IAssetSyncService sync,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(request);
        if (request.Items.Count == 0)
        {
            return Results.Problem(
                title: "Select at least one asset to stage.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var caller = ApiCaller.From(http);
        return Results.Ok(await sync.StageDraftRoeAsync(
            caller.TenantId,
            caller.Actor,
            request,
            Guid.NewGuid().ToString("N"),
            cancellationToken));
    }

    private static async Task<IResult> HistoryAsync(
        HttpContext http,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var entries = await audit.ReadAsync(caller.TenantId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(entries
            .Where(entry => entry.Action == "assets.sync.imported")
            .OrderByDescending(entry => entry.OccurredAtUtc)
            .Take(50)
            .Select(entry => new
            {
                entry.Sequence,
                entry.OccurredAtUtc,
                entry.ActorId,
                entry.Reason
            })
            .ToArray());
    }

    private static IResult? DenyPreview(HttpContext http)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return null;
        }

        return user.Has(Capability.ManageIntegrations)
            ? null
            : Results.Problem(
                title: "Connector preview requires ManageIntegrations.",
                statusCode: StatusCodes.Status403Forbidden);
    }

    private static IResult? DenyMutations(HttpContext http)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return null;
        }

        return user.Has(Capability.ManageIntegrations) || user.Has(Capability.ManageEngagements)
            ? null
            : Results.Problem(
                title: "Asset sync requires ManageIntegrations or ManageEngagements.",
                statusCode: StatusCodes.Status403Forbidden);
    }
}