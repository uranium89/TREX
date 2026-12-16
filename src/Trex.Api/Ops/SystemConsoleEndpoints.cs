using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Application.Identity;
using Trex.Application.Integrations;
using Trex.Application.Integrations.Siem;
using Trex.Application.Integrations.Webhooks;
using Trex.Application.Security;
using Trex.Application.SystemSettings;
using Trex.Infrastructure.Observability;

namespace Trex.Api.Ops;

public static class SystemConsoleEndpoints
{
    public static void MapSystemConsoleEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/system").AddEndpointFilter<ActorEndpointFilter>();

        group.MapGet("/logs", GetLogsAsync).RequireCapability(Capability.ManageTenants);
        group.MapGet("/settings", GetSettingsAsync);
        group.MapPut("/settings", SetSettingsAsync);
        group.MapPost("/settings/ssrf-check", CheckSsrfAsync);
        group.MapGet("/notifications/channels", ListChannelsAsync);
        group.MapPost("/notifications/{kind}/{id:guid}/test", TestChannelAsync);
        group.MapGet("/notifications/deliveries", ListDeliveriesAsync);
    }

    private static IResult GetLogsAsync(
        long? afterSeq,
        string? level,
        string? q,
        int? limit,
        LogRingBuffer buffer) =>
        Results.Ok(buffer.Snapshot(afterSeq ?? 0, level, q, limit ?? 200));

    private static async Task<IResult> GetSettingsAsync(
        HttpContext http,
        ISystemSettingsService settings,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await settings.GetAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> SetSettingsAsync(
        UpdateSystemSettingsRequest request,
        HttpContext http,
        ISystemSettingsService settings,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        return Results.Ok(await settings.SetAsync(caller.TenantId, request, cancellationToken));
    }

    private static async Task<IResult> CheckSsrfAsync(
        SsrfCheckRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (allowed, detail) = await OutboundUrlGuard.CheckAsync(request.Url, cancellationToken);
        return Results.Ok(new SsrfCheckResult(allowed, detail));
    }

    private static async Task<IResult> ListChannelsAsync(
        HttpContext http,
        IWebhookSubscriptionRepository webhooks,
        ISiemConfigurationRepository siem,
        ITicketConnectionRepository tickets,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var channels = new List<NotificationChannelView>();
        foreach (var webhook in await webhooks.ListAsync(caller.TenantId, cancellationToken))
        {
            channels.Add(new NotificationChannelView(
                "Webhook",
                webhook.Id,
                $"Webhook {webhook.Id.ToString("D")[..8]}",
                webhook.Url,
                webhook.IsEnabled,
                webhook.SecretName));
        }

        var siemConfig = await siem.FindAsync(caller.TenantId, cancellationToken);
        if (siemConfig is not null)
        {
            channels.Add(new NotificationChannelView(
                "Siem",
                Guid.Empty,
                $"SIEM ({siemConfig.Format})",
                siemConfig.Endpoint,
                siemConfig.IsEnabled,
                siemConfig.TokenSecretName));
        }

        foreach (var ticket in await tickets.ListAsync(caller.TenantId, cancellationToken))
        {
            channels.Add(new NotificationChannelView(
                ticket.Provider.ToString(),
                Guid.Empty,
                $"{ticket.Provider} ({ticket.ProjectKey})",
                ticket.BaseUrl,
                ticket.IsEnabled,
                ticket.TokenSecretName));
        }

        return Results.Ok(channels);
    }

    private static async Task<IResult> TestChannelAsync(
        string kind,
        Guid id,
        HttpContext http,
        IWebhookSubscriptionRepository webhooks,
        ISiemConfigurationRepository siem,
        ITicketConnectionRepository tickets,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        string? url = null;
        if (string.Equals(kind, "Webhook", StringComparison.OrdinalIgnoreCase))
        {
            var webhook = (await webhooks.ListAsync(caller.TenantId, cancellationToken))
                .FirstOrDefault(item => item.Id == id);
            url = webhook?.Url;
        }
        else if (string.Equals(kind, "Siem", StringComparison.OrdinalIgnoreCase))
        {
            url = (await siem.FindAsync(caller.TenantId, cancellationToken))?.Endpoint;
        }
        else
        {
            url = (await tickets.ListAsync(caller.TenantId, cancellationToken))
                .FirstOrDefault(item =>
                    string.Equals(item.Provider.ToString(), kind, StringComparison.OrdinalIgnoreCase))
                ?.BaseUrl;
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return Results.NotFound();
        }

        var (allowed, detail) = await OutboundUrlGuard.CheckAsync(url, cancellationToken);
        return allowed
            ? Results.Ok(new NotificationTestResult(
                "validated",
                "Configuration validated. This probe does not send a network request."))
            : Results.Problem(title: detail, statusCode: StatusCodes.Status400BadRequest);
    }

    private static IResult ListDeliveriesAsync() =>
        Results.Ok(new
        {
            items = Array.Empty<NotificationDeliveryView>(),
            note = "Delivery persistence is not enabled in this deployment."
        });

    private static IResult? DenyMutations(HttpContext http)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return null;
        }

        return user.Has(Capability.ManageIntegrations)
            ? null
            : Results.Problem(
                title: "System settings and notification tests require ManageIntegrations.",
                statusCode: StatusCodes.Status403Forbidden);
    }
}