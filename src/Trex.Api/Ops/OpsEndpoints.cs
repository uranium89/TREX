using Trex.Api.Governance;
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Tools;
using Trex.Application.Workspace;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;

namespace Trex.Api.Ops;

public static class OpsEndpoints
{
    public static void MapOpsEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var tools = app.MapGroup("/api/tools").AddEndpointFilter<ActorEndpointFilter>();
        tools.MapGet("/executions", ListExecutionsAsync);

        var workspace = app.MapGroup("/api/engagements").AddEndpointFilter<ActorEndpointFilter>();
        workspace.MapGet("/{id:guid}/workspace/files", ListWorkspaceAsync);
        workspace.MapGet("/{id:guid}/workspace/preview", PreviewWorkspaceAsync);

        var browser = app.MapGroup("/api/browser").AddEndpointFilter<ActorEndpointFilter>();
        browser.MapGet("/status", BrowserStatusAsync);
        browser.MapGet("/sessions", ListBrowserSessionsAsync);
        browser.MapPost("/sessions/{id:guid}/takeover", TakeoverAsync);
        browser.MapPost("/sessions/{id:guid}/handback", HandbackAsync);
    }

    private static async Task<IResult> ListExecutionsAsync(
        Guid? engagementId,
        string? tool,
        string? status,
        string? q,
        int? page,
        int? pageSize,
        HttpContext http,
        IToolExecutionCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await catalog.SearchAsync(
            caller.TenantId,
            new ToolExecutionQuery(engagementId, tool, status, q, page ?? 1, pageSize ?? 25),
            cancellationToken));
    }

    private static async Task<IResult> ListWorkspaceAsync(
        Guid id,
        string? path,
        HttpContext http,
        EngagementService engagements,
        IWorkspaceBrowserService workspace,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken)
                .ConfigureAwait(false) is null)
        {
            return Results.NotFound();
        }

        try
        {
            return Results.Ok(await workspace.ListAsync(
                caller.TenantId, id, path, cancellationToken).ConfigureAwait(false));
        }
        catch (WorkspaceAccessDeniedException exception)
        {
            await AuditTraversalAsync(audit, caller, id, path, exception, cancellationToken)
                .ConfigureAwait(false);
            return Results.Problem(
                title: "Workspace path rejected.",
                detail: exception.Message,
                statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> PreviewWorkspaceAsync(
        Guid id,
        string? path,
        HttpContext http,
        EngagementService engagements,
        IWorkspaceBrowserService workspace,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken)
                .ConfigureAwait(false) is null)
        {
            return Results.NotFound();
        }

        try
        {
            var preview = await workspace.PreviewAsync(
                caller.TenantId, id, path, cancellationToken).ConfigureAwait(false);
            if (preview is null)
            {
                return Results.NotFound();
            }

            if (preview.IsBinary)
            {
                return Results.Problem(
                    title: "Binary preview is not available.",
                    detail: "Only redacted UTF-8 text, JSON, and log files can be previewed.",
                    statusCode: StatusCodes.Status415UnsupportedMediaType);
            }

            return Results.Ok(preview);
        }
        catch (WorkspaceAccessDeniedException exception)
        {
            await AuditTraversalAsync(audit, caller, id, path, exception, cancellationToken)
                .ConfigureAwait(false);
            return Results.Problem(
                title: "Workspace path rejected.",
                detail: exception.Message,
                statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task AuditTraversalAsync(
        AuditService audit,
        ApiCaller caller,
        Guid engagementId,
        string? path,
        Exception exception,
        CancellationToken cancellationToken) =>
        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = caller.TenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = caller.Actor.Id,
                ActorCategory = caller.Actor.Category,
                Action = "workspace.path.denied",
                OccurredAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = AuditOutcome.Denied,
                Reason = $"Rejected workspace path '{path}': {exception.Message}"
            },
            cancellationToken).ConfigureAwait(false);

    private static IResult BrowserStatusAsync(IConfiguration configuration) =>
        Results.Ok(new SharedBrowserStatusView(
            configuration.GetValue("Trex:SharedBrowser:Enabled", false)));

    private static async Task<IResult> ListBrowserSessionsAsync(
        HttpContext http,
        IConfiguration configuration,
        IBrowserCaptureSessionStore sessions,
        ISharedBrowserLockStore locks,
        CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Trex:SharedBrowser:Enabled", false))
        {
            return Results.Problem(
                title: "Shared Browser is disabled by configuration.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var caller = ApiCaller.From(http);
        var active = await sessions.ListAsync(caller.TenantId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(active.Select(session =>
        {
            var sharedLock = locks.Find(session.Id);
            return new SharedBrowserSessionView(
                session.Id,
                session.EngagementId,
                session.TargetHost,
                session.TargetPort,
                session.State.ToString(),
                session.StartedBy,
                session.StartedAtUtc,
                sharedLock?.ActorId,
                sharedLock?.ExpiresAtUtc);
        }).ToArray());
    }

    private static async Task<IResult> TakeoverAsync(
        Guid id,
        HttpContext http,
        IConfiguration configuration,
        IBrowserCaptureSessionStore sessions,
        ISharedBrowserLockStore locks,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Trex:SharedBrowser:Enabled", false))
        {
            return Results.Problem(
                title: "Shared Browser is disabled by configuration.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var caller = ApiCaller.From(http);
        var session = await sessions.FindAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        if (session is null)
        {
            return Results.NotFound();
        }

        if (!session.IsActive || session.State != BrowserCaptureState.Active)
        {
            return Results.Problem(
                title: "Only an active browser session can be taken over.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var sharedLock = locks.Acquire(id, caller.Actor.Id, TimeSpan.FromMinutes(30));
        if (sharedLock is null)
        {
            return Results.Problem(
                title: "Another operator holds the browser takeover lock.",
                statusCode: StatusCodes.Status409Conflict);
        }

        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = caller.TenantId,
                EngagementId = session.EngagementId.ToString("D"),
                ActorId = caller.Actor.Id,
                ActorCategory = caller.Actor.Category,
                Action = "browser.takeover",
                OccurredAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = AuditOutcome.Allowed,
                Reason = $"Operator took over browser session {id:D} until {sharedLock.ExpiresAtUtc:O}. "
                    + "No automation, stealth, or CAPTCHA bypass was used."
            },
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(sharedLock);
    }

    private static async Task<IResult> HandbackAsync(
        Guid id,
        HttpContext http,
        IConfiguration configuration,
        IBrowserCaptureSessionStore sessions,
        ISharedBrowserLockStore locks,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Trex:SharedBrowser:Enabled", false))
        {
            return Results.Problem(
                title: "Shared Browser is disabled by configuration.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var caller = ApiCaller.From(http);
        var session = await sessions.FindAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        if (session is null)
        {
            return Results.NotFound();
        }

        if (!locks.Release(id, caller.Actor.Id))
        {
            return Results.Problem(
                title: "No takeover lock is held by this operator.",
                statusCode: StatusCodes.Status409Conflict);
        }

        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = caller.TenantId,
                EngagementId = session.EngagementId.ToString("D"),
                ActorId = caller.Actor.Id,
                ActorCategory = caller.Actor.Category,
                Action = "browser.handback",
                OccurredAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = AuditOutcome.Allowed,
                Reason = $"Operator handed back browser session {id:D}."
            },
            cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }
}