using System.Globalization;
using System.Net;

using Microsoft.Extensions.DependencyInjection;

using Trex.Api.Identity;
using Trex.Application.Agent;
using Trex.Application.Archive;
using Trex.Application.Audit;
using Trex.Application.Credentials;
using Trex.Application.Engagements;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Application.Reporting;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Agent;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Domain.Identity;
using Trex.Domain.Scope;
namespace Trex.Api.Governance;

/// <summary>HTTP boundary for engagement governance operations.</summary>
internal static class GovernanceEndpoints
{
    public static IEndpointRouteBuilder MapGovernanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup("/api/governance")
            .AddEndpointFilter<ActorEndpointFilter>();

        group.MapGet("/engagements", ListEngagementsAsync);
        group.MapGet("/engagements/{id:guid}", GetEngagementAsync);
        group.MapPost("/engagements", CreateEngagementAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/engagements/workspace", CreateWorkspaceEngagementAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/engagements/from-url", CreateUrlEngagementAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPut("/engagements/{id:guid}/metadata", UpdateEngagementMetadataAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/engagements/{id:guid}/star", ToggleStarAsync);
        group.MapGet("/categories", ListCategoriesAsync);
        group.MapPost("/categories", CreateCategoryAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPut("/categories/{categoryId:guid}", UpdateCategoryAsync).RequireCapability(Capability.ManageEngagements);
        group.MapDelete("/categories/{categoryId:guid}", DeleteCategoryAsync).RequireCapability(Capability.ManageEngagements);
        group.MapGet("/settings/concurrency", GetConcurrencyAsync);
        group.MapPut("/settings/concurrency", SetConcurrencyAsync).RequireCapability(Capability.ManageEngagements);
        group.MapGet("/archives", ListArchivesAsync);
        group.MapPost("/engagements/{id:guid}/archive", ArchiveEngagementAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/archives/{archiveId:guid}/restore", RestoreArchiveAsync).RequireCapability(Capability.ManageEngagements);
        group.MapGet("/search", SearchAsync);
        group.MapGet("/dashboard", GetDashboardAsync);
        group.MapGet("/findings", ListFindingsAsync);
        group.MapGet("/assets", SearchAssetsAsync);
        group.MapGet("/llm/recording", ListLlmCallsAsync);
        group.MapGet("/llm/recording/summary", GetLlmRecordingSummaryAsync);
        group.MapGet("/findings/{findingId:guid}", GetFindingAsync);
        group.MapPost("/engagements/{id:guid}/findings", CreateFindingAsync).RequireCapability(Capability.RunEngagement);
        group.MapPost("/findings/{findingId:guid}/severity", ReviewFindingSeverityAsync).RequireCapability(Capability.VerifyFindings);
        group.MapPost("/findings/{findingId:guid}/verify", VerifyFindingAsync).RequireCapability(Capability.VerifyFindings);
        group.MapGet("/findings/{findingId:guid}/transitions", ListFindingTransitionsAsync);
        group.MapGet("/findings/{findingId:guid}/retests", ListFindingRetestsAsync);
        group.MapPost("/findings/{findingId:guid}/retests", CreateFindingRetestAsync).RequireCapability(Capability.VerifyFindings);
        group.MapGet("/approvals/pending-count", PendingApprovalCountAsync);
        group.MapGet("/approvals", ListApprovalRecordsAsync);
        group.MapGet("/interception-rules", ListInterceptionRulesAsync);
        group.MapPost("/interception-rules", CreateInterceptionRuleAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPut("/interception-rules/{ruleId:guid}", UpdateInterceptionRuleAsync).RequireCapability(Capability.ManageEngagements);
        group.MapDelete("/interception-rules/{ruleId:guid}", DeleteInterceptionRuleAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/interception-rules/test", TestInterceptionRuleAsync).RequireCapability(Capability.ManageEngagements);
        group.MapGet("/asset-interception", ListAssetInterceptionAsync);
        group.MapPost("/asset-interception", CreateAssetInterceptionAsync).RequireCapability(Capability.ManageEngagements);
        group.MapDelete("/asset-interception/{ruleId:guid}", DeleteAssetInterceptionAsync).RequireCapability(Capability.ManageEngagements);

        group.MapPost("/engagements/{id:guid}/submit", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.SubmitForApproval, request, engagements, roe, clock)).RequireCapability(Capability.ManageEngagements);

        group.MapPost("/engagements/{id:guid}/return-for-changes", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.ReturnForChanges, request, engagements, roe, clock)).RequireCapability(Capability.ManageEngagements);

        group.MapPost("/engagements/{id:guid}/approve", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Approve, request, engagements, roe, clock)).RequireCapability(Capability.ApproveActions);

        group.MapPost("/engagements/{id:guid}/start", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock,
                PlannerTriggerService triggers, IEngagementWorkspaceService workspace) =>
            TransitionAsync(http, id, EngagementTransitionKind.Start, request, engagements, roe, clock, triggers, workspace)).RequireCapability(Capability.RunEngagement);

        group.MapPost("/engagements/{id:guid}/pause", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Pause, request, engagements, roe, clock)).RequireCapability(Capability.RunEngagement);

        group.MapPost("/engagements/{id:guid}/resume", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock,
                PlannerTriggerService triggers, IEngagementWorkspaceService workspace) =>
            TransitionAsync(http, id, EngagementTransitionKind.Resume, request, engagements, roe, clock, triggers, workspace)).RequireCapability(Capability.RunEngagement);

        group.MapPost("/engagements/{id:guid}/complete", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Complete, request, engagements, roe, clock)).RequireCapability(Capability.RunEngagement);

        group.MapPost("/engagements/{id:guid}/abort", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Abort, request, engagements, roe, clock)).RequireCapability(Capability.RunEngagement);

        group.MapPost("/engagements/{id:guid}/run-cycle", RunCycleAsync).RequireCapability(Capability.RunEngagement);
        group.MapGet("/engagements/{id:guid}/runner-status", RunnerStatusAsync);

        group.MapGet("/engagements/{id:guid}/roe", ListRoeAsync);
        group.MapPost("/engagements/{id:guid}/roe", CreateRoeAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/engagements/{id:guid}/roe/{version:int}/approve", ApproveRoeAsync).RequireCapability(Capability.ApproveActions);

        group.MapGet("/engagements/{id:guid}/policy", GetPolicyAsync);
        group.MapPut("/engagements/{id:guid}/policy", ConfigurePolicyAsync).RequireCapability(Capability.ManageEngagements);

        group.MapGet("/engagements/{id:guid}/approvals", ListApprovalsAsync);
        group.MapPost("/engagements/{id:guid}/approvals", CreateApprovalAsync);
        group.MapPost("/approvals/{approvalId:guid}/approve", ApproveApprovalAsync).RequireCapability(Capability.ApproveActions);
        group.MapPost("/approvals/{approvalId:guid}/deny", DenyApprovalAsync).RequireCapability(Capability.ApproveActions);

        group.MapPost("/engagements/{id:guid}/stop", StopEngagementAsync).RequireCapability(Capability.RunEngagement);
        group.MapPost("/engagements/{id:guid}/clear-stop", ClearEngagementStopAsync).RequireCapability(Capability.RunEngagement);
        group.MapPost("/stop/global", StopGlobalAsync).RequireCapability(Capability.ManageTenants);
        group.MapPost("/clear-global-stop", ClearGlobalStopAsync).RequireCapability(Capability.ManageTenants);

        group.MapGet("/engagements/{id:guid}/audit", ListAuditAsync);
        group.MapPost("/engagements/{id:guid}/scope/evaluate", EvaluateScopeAsync);
        group.MapGet("/templates", ListTemplatesAsync);
        group.MapGet("/engagements/{id:guid}/traces", SearchTracesAsync);
        group.MapGet("/engagements/{id:guid}/traces/{traceId:guid}", GetTraceAsync);
        group.MapGet("/engagements/{id:guid}/graph", GetGraphAsync);
        group.MapGet("/engagements/{id:guid}/coverage", GetCoverageAsync);
        group.MapGet("/engagements/{id:guid}/intents", ListIntentsAsync);
        group.MapGet("/engagements/{id:guid}/test-assets", ListTestAssetsAsync);
        group.MapGet("/engagements/{id:guid}/retests", ListEngagementRetestsAsync);
        group.MapGet("/engagements/{id:guid}/credentials", ListCredentialsAsync);
        group.MapPost("/engagements/{id:guid}/credentials", StoreCredentialAsync).RequireCapability(Capability.ManageEngagements);
        group.MapPost("/credentials/{credentialId:guid}/reveal", RevealCredentialAsync).RequireCapability(Capability.ReadRawEvidence);
        group.MapGet("/engagements/{id:guid}/approvals/history", ListApprovalHistoryAsync);
        group.MapGet("/engagements/{id:guid}/broadcast", BroadcastAsync);
        group.MapGet("/engagements/{id:guid}/sessions", GetSessionsAsync);
        group.MapGet("/engagements/{id:guid}/reports/preview", ReportPreviewAsync);
        group.MapGet("/engagements/{id:guid}/reports/download", ReportDownloadAsync);

        return endpoints;
    }

    private static async Task<IResult> ListEngagementsAsync(
        HttpContext http,
        EngagementService engagements,
        IEngagementWorkspaceService workspace,
        string? q,
        string? status,
        Guid? categoryId,
        int? page,
        int? pageSize,
        bool? archived,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var hasWorkspaceQuery = q is not null
            || status is not null
            || categoryId is not null
            || page is not null
            || pageSize is not null
            || archived is not null;
        if (!hasWorkspaceQuery)
        {
            var items = await engagements.ListAsync(caller.TenantId, cancellationToken);
            return Results.Ok(items.Select(GovernanceMapper.ToListItem).ToArray());
        }

        EngagementState? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<EngagementState>(status, true, out var value))
            {
                return Results.Problem(
                    title: "Unknown engagement status.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            parsedStatus = value;
        }

        var result = await workspace.ListAsync(
            caller.TenantId,
            new EngagementListQuery(
                archived ?? false,
                q,
                parsedStatus,
                categoryId,
                page ?? 1,
                pageSize ?? 20),
            cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> CreateWorkspaceEngagementAsync(
        CreateWorkspaceEngagementRequest request,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var row = await workspace.CreateAsync(
            caller.TenantId,
            caller.Actor.Id,
            request,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Created($"/api/governance/engagements/{row.Id}", row);
    }

    private static async Task<IResult> UpdateEngagementMetadataAsync(
        Guid id,
        UpdateEngagementMetadataRequest request,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var row = await workspace.UpdateMetadataAsync(
            caller.TenantId, caller.Actor.Id, id, request, cancellationToken);
        return row is null ? Results.NotFound() : Results.Ok(row);
    }

    private static async Task<IResult> ToggleStarAsync(
        Guid id,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var row = await workspace.ToggleStarAsync(caller.TenantId, id, cancellationToken);
        return row is null ? Results.NotFound() : Results.Ok(row);
    }

    private static async Task<IResult> ListCategoriesAsync(
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await workspace.ListCategoriesAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> CreateCategoryAsync(
        CreateCategoryRequest request,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var category = await workspace.CreateCategoryAsync(
            caller.TenantId, request, cancellationToken);
        return Results.Created($"/api/governance/categories/{category.Id}", category);
    }

    private static async Task<IResult> UpdateCategoryAsync(
        Guid categoryId,
        CreateCategoryRequest request,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var category = await workspace.UpdateCategoryAsync(
            caller.TenantId, categoryId, request, cancellationToken);
        return category is null ? Results.NotFound() : Results.Ok(category);
    }

    private static async Task<IResult> DeleteCategoryAsync(
        Guid categoryId,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var deleted = await workspace.DeleteCategoryAsync(
            caller.TenantId, categoryId, cancellationToken);
        return deleted ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> GetConcurrencyAsync(
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await workspace.GetConcurrencyAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> SetConcurrencyAsync(
        ConcurrencySettingsView request,
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await workspace.SetConcurrencyAsync(
            caller.TenantId, request.MaxConcurrentWorkers, cancellationToken));
    }

    private static async Task<IResult> ListArchivesAsync(
        HttpContext http,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await workspace.ListArchivesAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> ArchiveEngagementAsync(
        Guid id,
        HttpContext http,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (services.GetService<ArchiveService>() is not { } archive)
        {
            return ArchiveUnavailable();
        }

        var caller = ApiCaller.From(http);
        var record = await archive.ArchiveAsync(
            ResolveUser(http, caller),
            caller.TenantId,
            id,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(ToArchiveSummary(record));
    }

    private static async Task<IResult> RestoreArchiveAsync(
        Guid archiveId,
        HttpContext http,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (services.GetService<ArchiveService>() is not { } archive)
        {
            return ArchiveUnavailable();
        }

        var caller = ApiCaller.From(http);
        var result = await archive.RestoreAsync(
            ResolveUser(http, caller),
            caller.TenantId,
            archiveId,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(new
        {
            archiveId = result.ArchiveId,
            engagementId = result.EngagementId,
            alreadyRestored = result.AlreadyRestored
        });
    }

    private static IResult ArchiveUnavailable() =>
        Results.Problem(
            title: "Archive services are not configured for this deployment.",
            statusCode: StatusCodes.Status503ServiceUnavailable);

    /// <summary>
    /// <summary>
    /// The real signed-in principal. Only the development header fallback (never enabled on
    /// an exposed deployment) synthesizes a role, because it has no role model.
    /// </summary>
    private static Trex.Application.Identity.AuthenticatedUser ResolveUser(
        HttpContext http,
        ApiCaller caller) =>
        http.Items[Trex.Api.Identity.IdentityEndpoints.UserItemKey]
            as Trex.Application.Identity.AuthenticatedUser
        ?? Trex.Application.Identity.AuthenticatedUser.Create(
            caller.Actor.Id,
            caller.TenantId,
            [Trex.Domain.Identity.TrexRole.EngagementLead]);

    /// <summary>
    /// Resolution for the scope badge. An unresolvable name is not an error there: the badge
    /// falls back to a name-level check instead of claiming authorization.
    /// </summary>
    private static async Task<IPAddress[]> ResolveForBadgeAsync(
        Trex.Application.Scope.IScopeResolver resolver,
        string host,
        CancellationToken cancellationToken)
    {
        try
        {
            var addresses = await resolver.ResolveAsync(host, cancellationToken)
                .ConfigureAwait(false);
            return addresses.ToArray();
        }
        catch (Trex.Application.Scope.ScopeResolutionException)
        {
            return [];
        }
    }

    private static EngagementArchiveSummary ToArchiveSummary(
        Trex.Application.Archive.EngagementArchive record) =>
        new(
            record.Id,
            record.EngagementId,
            record.Status.ToString(),
            record.CreatedAtUtc,
            record.RestoredAtUtc,
            record.RestoredEngagementId,
            record.FailureReason);

    private static readonly (string Title, string Group, string Route)[] NavigationTargets =
    [
        ("Dashboard", "Functions", "/dashboard"),
        ("Chat", "Functions", "/chat"),
        ("Tasks", "Functions", "/engagements"),
        ("Findings", "Functions", "/findings"),
        ("Traffic", "Functions", "/traffic"),
        ("Tool Execution", "Functions", "/tool-execution"),
        ("LLM Recording", "Functions", "/llm-recording"),
        ("Assets", "Functions", "/assets"),
        ("Asset Sync", "Functions", "/asset-sync"),
        ("Workspace", "Functions", "/workspace"),
        ("LLM", "System", "/system/llm"),
        ("Agent", "System", "/system/agents"),
        ("MCP", "System", "/system/mcp"),
        ("Skill", "System", "/system/skills"),
        ("Tools", "System", "/system/tools"),
        ("Notifications", "System", "/system/notifications"),
        ("Interception Rules", "System", "/system/interception-rules"),
        ("Asset Interception", "System", "/system/asset-interception"),
        ("Approval Records", "System", "/system/approvals"),
        ("Logs", "System", "/system/logs"),
        ("System Settings", "System", "/system/settings"),
        ("Templates", "System", "/templates")
    ];

    private const int SearchResultLimit = 20;

    private static async Task<IResult> SearchAsync(
        string? q,
        HttpContext http,
        EngagementService engagements,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var query = (q ?? string.Empty).Trim();
        if (query.Length > 200)
        {
            query = query[..200];
        }

        var items = new List<GlobalSearchResultItem>();
        if (query.Length > 0)
        {
            var matches = await engagements.ListAsync(caller.TenantId, cancellationToken)
                .ConfigureAwait(false);

            foreach (var engagement in matches
                .Where(engagement => engagement.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || engagement.Id.ToString("D").Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(engagement => engagement.UpdatedAtUtc)
                .Take(SearchResultLimit))
            {
                items.Add(new GlobalSearchResultItem(
                    "engagement",
                    engagement.Id.ToString("D"),
                    engagement.Name,
                    $"{engagement.State} · {engagement.Id.ToString("D")[..8]}",
                    $"/engagements/{engagement.Id:D}"));
            }

            foreach (var target in NavigationTargets
                .Where(target => target.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || target.Group.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(target => target.Title, StringComparer.Ordinal))
            {
                if (items.Count >= SearchResultLimit)
                {
                    break;
                }

                items.Add(new GlobalSearchResultItem(
                    "page",
                    target.Route,
                    target.Title,
                    target.Group,
                    target.Route));
            }
        }

        return Results.Ok(new GlobalSearchResponse(items));
    }

    private static async Task<IResult> GetDashboardAsync(
        HttpContext http,
        IDashboardQueryService dashboard,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var summary = await dashboard.GetAsync(caller.TenantId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(summary);
    }

    private static async Task<IResult> PendingApprovalCountAsync(
        HttpContext http,
        IApprovalRepository approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var count = await approvals.CountPendingAsync(caller.TenantId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new { pendingCount = count });
    }

    private static async Task<IResult> GetEngagementAsync(
        Guid id,
        HttpContext http,
        EngagementService engagements,
        RoeService roe,
        ActionPolicyService policies,
        ApprovalService approvals,
        KillSwitchService killSwitch,
        TemplateService templates,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var detail = await BuildDetailAsync(
            id, http, engagements, roe, policies, approvals, killSwitch, templates, workspace, cancellationToken);
        return detail is null ? Results.NotFound() : Results.Ok(detail);
    }

    private static async Task<IResult> CreateUrlEngagementAsync(
        CreateUrlEngagementRequest request,
        HttpContext http,
        UrlEngagementSetupService setup,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (http.Items[IdentityEndpoints.UserItemKey] is AuthenticatedUser user
            && !user.Has(Capability.ManageEngagements))
        {
            return Results.Problem(
                title: "Creating an engagement requires ManageEngagements.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var response = await setup.CreateFromUrlAsync(
            caller.TenantId,
            caller.Actor,
            request,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Created(
            $"/api/governance/engagements/{response.Engagement.Id}",
            response);
    }

    private static async Task<IResult> CreateEngagementAsync(
        CreateEngagementRequest request,
        HttpContext http,
        EngagementService engagements,
        TemplateService templates,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var engagement = request.TemplateId is null
            ? await engagements.CreateAsync(
                caller.TenantId, request.Name, caller.Actor, Guid.NewGuid().ToString("N"), cancellationToken)
            : await templates.StartEngagementAsync(
                caller.TenantId,
                request.TemplateId.Value,
                request.Name,
                caller.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken);

        return Results.Created(
            $"/api/governance/engagements/{engagement.Id}",
            GovernanceMapper.ToListItem(engagement));
    }

    private static async Task<IResult> TransitionAsync(
        HttpContext http,
        Guid id,
        EngagementTransitionKind kind,
        TransitionRequest request,
        EngagementService engagements,
        RoeService roe,
        IClock clock,
        PlannerTriggerService? triggers = null,
        IEngagementWorkspaceService? workspace = null)
    {
        var caller = ApiCaller.From(http);
        var correlationId = Guid.NewGuid().ToString("N");

        IEngagementAuthorization? authorization = null;
        if (kind is EngagementTransitionKind.Start or EngagementTransitionKind.Resume)
        {
            authorization = await roe.GetAuthorizationAsync(
                caller.TenantId, id, clock.UtcNow, http.RequestAborted);
            if (authorization is null)
            {
                return Results.Problem(
                    title: "A current approved Rules of Engagement is required.",
                    statusCode: StatusCodes.Status409Conflict);
            }
        }

        var engagement = await engagements.TransitionAsync(
            caller.TenantId,
            id,
            kind,
            caller.Actor,
            correlationId,
            request.Reason,
            authorization,
            http.RequestAborted);

        if (kind is EngagementTransitionKind.Start or EngagementTransitionKind.Resume
            && triggers is not null
            && workspace is not null)
        {
            var targetUrl = await workspace
                .GetTargetUrlAsync(caller.TenantId, id, http.RequestAborted)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(targetUrl))
            {
                triggers.Enqueue(
                    PlannerTriggerKind.EngagementStateChanged,
                    caller.TenantId,
                    id,
                    new PlanRequest(targetUrl, $"Assess {targetUrl}", "runner-v1", []),
                    caller.Actor,
                    correlationId);
            }
        }

        return Results.Ok(GovernanceMapper.ToListItem(engagement));
    }

    private static async Task<IResult> RunCycleAsync(
        Guid id,
        HttpContext http,
        EngagementRunnerCoordinator runner,
        CancellationToken cancellationToken)
    {
        if (DenyRunner(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var summary = await runner
            .RunCycleAsync(
                caller.TenantId,
                id,
                caller.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken)
            .ConfigureAwait(false);
        return summary.Status == RunnerCycleStatus.Blocked
            ? Results.Problem(title: summary.Reason, statusCode: StatusCodes.Status409Conflict)
            : Results.Ok(summary);
    }

    private static async Task<IResult> RunnerStatusAsync(
        Guid id,
        HttpContext http,
        EngagementRunnerCoordinator runner,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(
            await runner.GetStatusAsync(caller.TenantId, id, cancellationToken)
                .ConfigureAwait(false));
    }

    private static IResult? DenyRunner(HttpContext http)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return null;
        }

        return user.Has(Capability.RunEngagement)
            ? null
            : Results.Problem(
                title: "Running an assessment requires RunEngagement.",
                statusCode: StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> ListRoeAsync(
        Guid id,
        HttpContext http,
        RoeService roe,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var items = await roe.ListAsync(caller.TenantId, id, cancellationToken);
        return Results.Ok(items.Select(GovernanceMapper.ToSummary).ToArray());
    }

    private static async Task<IResult> CreateRoeAsync(
        Guid id,
        CreateRoeRequest request,
        HttpContext http,
        RoeService roe,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);

        var content = new RoeContent
        {
            AuthorizingParty = request.AuthorizingParty,
            DocumentHash = request.DocumentHash,
            SignatureMetadata = request.SignatureMetadata,
            ValidFromUtc = request.ValidFromUtc,
            ValidUntilUtc = request.ValidUntilUtc,
            TimeZoneId = request.TimeZoneId,
            AllowRules = request.AllowRules
                .Select(pattern => ScopeRule.Create(ScopeListKind.Allow, pattern))
                .ToArray(),
            DenyRules = request.DenyRules
                .Select(pattern => ScopeRule.Create(ScopeListKind.Deny, pattern))
                .ToArray(),
            PermittedActionClasses = request.PermittedActionClasses,
            RateLimits = request.RateLimits
                .Select(limit => RateLimit.Create(
                    limit.Name,
                    limit.MaxActions,
                    TimeSpan.FromSeconds(limit.WindowSeconds)))
                .ToArray()
        };

        var created = await roe.CreateDraftAsync(
            caller.TenantId, id, content, caller.Actor, Guid.NewGuid().ToString("N"), cancellationToken);
        return Results.Created(
            $"/api/governance/engagements/{id}/roe",
            GovernanceMapper.ToSummary(created));
    }

    private static async Task<IResult> ApproveRoeAsync(
        Guid id,
        int version,
        HttpContext http,
        RoeService roe,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var approved = await roe.ApproveAsync(
            caller.TenantId,
            id,
            version,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToSummary(approved));
    }

    private static async Task<IResult> GetPolicyAsync(
        Guid id,
        HttpContext http,
        ActionPolicyService policies,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var policy = await policies.FindAsync(caller.TenantId, id, cancellationToken);
        return policy is null ? Results.NotFound() : Results.Ok(GovernanceMapper.ToSummary(policy));
    }

    private static async Task<IResult> ConfigurePolicyAsync(
        Guid id,
        ConfigureActionPolicyRequest request,
        HttpContext http,
        ActionPolicyService policies,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var policy = await policies.ConfigureAsync(
            caller.TenantId,
            id,
            request.Modes,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToSummary(policy));
    }

    private static async Task<IResult> ListApprovalsAsync(
        Guid id,
        HttpContext http,
        ApprovalService approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var items = await approvals.ListPendingAsync(caller.TenantId, id, cancellationToken);
        return Results.Ok(items.Select(GovernanceMapper.ToSummary).ToArray());
    }

    private static async Task<IResult> CreateApprovalAsync(
        Guid id,
        CreateApprovalRequest request,
        HttpContext http,
        ApprovalService approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var approval = await approvals.CreateAsync(
            caller.TenantId,
            id,
            request.ActionName,
            request.ActionClass,
            request.TargetHost,
            request.TargetPort,
            request.Reason,
            caller.Actor,
            request.ExpiresAtUtc,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Created(
            $"/api/governance/approvals/{approval.Id}",
            GovernanceMapper.ToSummary(approval));
    }

    private static async Task<IResult> ApproveApprovalAsync(
        Guid approvalId,
        DecisionRequest request,
        HttpContext http,
        ApprovalService approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var approval = await approvals.ApproveAsync(
            caller.TenantId,
            approvalId,
            caller.Actor,
            request.Reason,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToSummary(approval));
    }

    private static async Task<IResult> DenyApprovalAsync(
        Guid approvalId,
        DecisionRequest request,
        HttpContext http,
        ApprovalService approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var approval = await approvals.DenyAsync(
            caller.TenantId,
            approvalId,
            caller.Actor,
            request.Reason,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToSummary(approval));
    }

    private static async Task<IResult> StopEngagementAsync(
        Guid id,
        StopRequest request,
        HttpContext http,
        KillSwitchService killSwitch,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var state = await killSwitch.StopEngagementAsync(
            caller.TenantId,
            id,
            caller.Actor,
            request.Reason,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToSummary(state));
    }

    private static async Task<IResult> ClearEngagementStopAsync(
        Guid id,
        HttpContext http,
        KillSwitchService killSwitch,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        await killSwitch.ClearEngagementAsync(
            caller.TenantId, id, caller.Actor, Guid.NewGuid().ToString("N"), cancellationToken);
        var state = await killSwitch.GetStateAsync(
            caller.TenantId, StopScope.Engagement, id, cancellationToken);
        return state is null ? Results.NotFound() : Results.Ok(GovernanceMapper.ToSummary(state));
    }

    private static async Task<IResult> StopGlobalAsync(
        StopRequest request,
        HttpContext http,
        KillSwitchService killSwitch,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var state = await killSwitch.StopGlobalAsync(
            caller.Actor,
            request.Reason,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToSummary(state));
    }

    private static async Task<IResult> ClearGlobalStopAsync(
        HttpContext http,
        KillSwitchService killSwitch,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        await killSwitch.ClearGlobalAsync(
            caller.Actor, Guid.NewGuid().ToString("N"), cancellationToken);
        var state = await killSwitch.GetStateAsync(
            StopState.GlobalTenantId, StopScope.Global, Guid.Empty, cancellationToken);
        return state is null ? Results.NotFound() : Results.Ok(GovernanceMapper.ToSummary(state));
    }

    private static async Task<IResult> ListAuditAsync(
        Guid id,
        int? limit,
        HttpContext http,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var entries = await audit.ReadAsync(caller.TenantId, id.ToString("D"), cancellationToken);
        var take = Math.Clamp(limit ?? 50, 1, 200);
        return Results.Ok(
            entries.OrderByDescending(entry => entry.Sequence).Take(take).Select(GovernanceMapper.ToView).ToArray());
    }

    private static async Task<IResult> EvaluateScopeAsync(
        Guid id,
        ScopeEvaluationRequest request,
        HttpContext http,
        ScopeEvaluator scope,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var decision = await scope.EvaluateAsync(
            caller.TenantId,
            id,
            request.Host,
            request.Port,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(GovernanceMapper.ToView(decision));
    }

    private static async Task<IResult> ListTemplatesAsync(
        HttpContext http,
        TemplateService templates,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var items = await templates.ListAsync(caller.TenantId, cancellationToken);
        return Results.Ok(items.Select(GovernanceMapper.ToListItem).ToArray());
    }

    private static async Task<IResult> SearchTracesAsync(
        Guid id,
        int? limit,
        DateTimeOffset? before,
        Guid? intentId,
        string? workerId,
        string? tool,
        string? source,
        string? search,
        HttpContext http,
        TraceService traces,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        TraceSource? sourceFilter = null;
        if (!string.IsNullOrWhiteSpace(source))
        {
            if (!Enum.TryParse<TraceSource>(source, ignoreCase: true, out var parsed)
                || !Enum.IsDefined(parsed))
            {
                return Results.Problem(
                    title: "Invalid trace source.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            sourceFilter = parsed;
        }

        var page = await traces.SearchAsync(
            caller.TenantId,
            id,
            new TraceSearchQuery(limit, before, intentId, workerId, tool, sourceFilter, search),
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Ok(page);
    }

    private static async Task<IResult> GetTraceAsync(
        Guid id,
        Guid traceId,
        HttpContext http,
        TraceService traces,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var trace = await traces.GetAsync(
            caller.TenantId,
            id,
            traceId,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return trace is null ? Results.NotFound() : Results.Ok(trace);
    }

    private static async Task<IResult> GetGraphAsync(
        Guid id,
        HttpContext http,
        GraphService graph,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var snapshot = await graph.GetSnapshotAsync(caller.TenantId, id, cancellationToken);
        return Results.Ok(GovernanceMapper.ToView(snapshot));
    }

    private static async Task<IResult> GetCoverageAsync(
        Guid id,
        HttpContext http,
        GraphService graph,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var coverage = await graph.GetCoverageAsync(caller.TenantId, id, cancellationToken);
        return Results.Ok(coverage);
    }

    private static async Task<IResult> ListIntentsAsync(
        Guid id,
        HttpContext http,
        IPlanRepository plans,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var intents = await plans.ListIntentsAsync(caller.TenantId, id, cancellationToken);
        return Results.Ok(intents.Select(GovernanceMapper.ToView).ToArray());
    }

    private static async Task<IResult> GetSessionsAsync(
        Guid id,
        HttpContext http,
        EngagementService engagements,
        AuditService audit,
        IPlanRepository plans,
        ITraceRepository traces,
        Trex.Application.Time.IClock clock,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var engagement = await engagements.FindAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        if (engagement is null)
        {
            return Results.NotFound();
        }

        var main = new List<SessionEvent>();
        var planner = new List<SessionEvent>();
        var system = new List<SessionEvent>();
        var workers = new List<SessionEvent>();

        var auditEntries = await audit
            .ReadAsync(caller.TenantId, id.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        foreach (var entry in auditEntries)
        {
            var item = new SessionEvent(
                $"audit:{entry.Sequence}",
                "system",
                "audit",
                entry.Action,
                entry.Reason ?? entry.Outcome.ToString(),
                entry.ActorId,
                null,
                entry.OccurredAtUtc);
            system.Add(item);
            if (entry.Action.StartsWith("engagement.", StringComparison.Ordinal)
                || entry.Action.StartsWith("approval.", StringComparison.Ordinal))
            {
                main.Add(item);
            }
        }

        var intents = await plans.ListIntentsAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        foreach (var intent in intents)
        {
            var item = new SessionEvent(
                $"intent:{intent.Id:D}",
                "planner",
                "intent",
                $"{intent.Kind} {intent.ActionName ?? intent.Goal}",
                $"{intent.Status} · {intent.TargetHost ?? "no target"}"
                    + (intent.TargetPort is null ? string.Empty : $":{intent.TargetPort}"),
                intent.ClaimedBy,
                intent.ClaimedBy,
                intent.UpdatedAtUtc);
            planner.Add(item);
            if (intent.ClaimedBy is not null)
            {
                workers.Add(item);
            }
        }

        var tracePage = await traces.SearchAsync(
            caller.TenantId,
            id,
            new TraceSearchQuery(Limit: 200),
            200,
            cancellationToken).ConfigureAwait(false);
        foreach (var trace in tracePage.Items)
        {
            var item = new SessionEvent(
                $"trace:{trace.Id:D}",
                trace.Source == Trex.Domain.Agent.TraceSource.System ? "system" : "worker",
                trace.Source.ToString(),
                $"{trace.Source} {trace.ToolName ?? trace.WorkerId}",
                Excerpt(trace.Content, 300),
                trace.WorkerId,
                trace.WorkerId,
                trace.CreatedAtUtc);
            workers.Add(item);
            if (trace.Source is Trex.Domain.Agent.TraceSource.Model or Trex.Domain.Agent.TraceSource.System)
            {
                main.Add(item);
            }

            if (trace.Source == Trex.Domain.Agent.TraceSource.System)
            {
                system.Add(item);
            }
        }

        var workerSummary = workers
            .Where(item => !string.IsNullOrWhiteSpace(item.WorkerId))
            .GroupBy(item => item.WorkerId!, StringComparer.Ordinal)
            .Select(group => new SessionWorker(
                group.Key,
                group.Count(),
                group.Max(item => (DateTimeOffset?)item.OccurredAtUtc)))
            .OrderByDescending(item => item.LastSeenUtc)
            .ToArray();

        static IReadOnlyList<SessionEvent> Latest(IEnumerable<SessionEvent> items) =>
            items.OrderByDescending(item => item.OccurredAtUtc).Take(100).ToArray();

        return Results.Ok(new SessionStreamView(
            id,
            workerSummary,
            Latest(main),
            Latest(planner),
            Latest(system),
            Latest(workers),
            clock.UtcNow));
    }

    private static async Task<IResult> SearchAssetsAsync(
        string? q,
        int? page,
        int? pageSize,
        HttpContext http,
        IGlobalAssetCatalog assets,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await assets.SearchAsync(
            caller.TenantId,
            new AssetSearchQuery(q, page ?? 1, pageSize ?? 50),
            cancellationToken));
    }

    private static async Task<IResult> ListApprovalRecordsAsync(
        string? status,
        string? decidedBy,
        int? page,
        int? pageSize,
        HttpContext http,
        IGlobalApprovalQuery approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await approvals.ListAsync(
            caller.TenantId,
            new ApprovalRecordQuery(status, decidedBy, page ?? 1, pageSize ?? 20),
            cancellationToken));
    }

    private static async Task<IResult> ListInterceptionRulesAsync(
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await rules.ListRulesAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> CreateInterceptionRuleAsync(
        CreateInterceptionRuleRequest request,
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var rule = await rules.AddRuleAsync(caller.TenantId, request, cancellationToken)
            .ConfigureAwait(false);
        return Results.Created($"/api/governance/interception-rules/{rule.Id}", rule);
    }

    private static async Task<IResult> UpdateInterceptionRuleAsync(
        Guid ruleId,
        CreateInterceptionRuleRequest request,
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var rule = await rules.UpdateRuleAsync(caller.TenantId, ruleId, request, cancellationToken)
            .ConfigureAwait(false);
        return rule is null ? Results.NotFound() : Results.Ok(rule);
    }

    private static async Task<IResult> DeleteInterceptionRuleAsync(
        Guid ruleId,
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var deleted = await rules.DeleteRuleAsync(caller.TenantId, ruleId, cancellationToken)
            .ConfigureAwait(false);
        return deleted ? Results.NoContent() : Results.NotFound();
    }

    private static IResult TestInterceptionRuleAsync(InterceptionRuleTestRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.MatcherKind.ToLowerInvariant() switch
        {
            "argvprefix" => ArgvPrefixMatcher.Matches(
                request.Pattern, request.Command, out var reason)
                ? Results.Ok(new InterceptionRuleTestResult(true, reason, false))
                : Results.Ok(new InterceptionRuleTestResult(false, reason, false)),
            "regex" => TestRegex(request.Pattern, request.Command),
            _ => Results.Ok(new InterceptionRuleTestResult(
                request.Command.Contains(request.Pattern, StringComparison.OrdinalIgnoreCase),
                "Literal substring match.",
                false))
        };
    }

    private static IResult TestRegex(string pattern, string command)
    {
        try
        {
            var matched = System.Text.RegularExpressions.Regex.IsMatch(
                command,
                pattern,
                System.Text.RegularExpressions.RegexOptions.None,
                TimeSpan.FromMilliseconds(250));
            return Results.Ok(new InterceptionRuleTestResult(matched, "Regex match.", false));
        }
        catch (ArgumentException exception)
        {
            return Results.Ok(new InterceptionRuleTestResult(false, exception.Message, false));
        }
    }

    private static async Task<IResult> ListAssetInterceptionAsync(
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await rules.ListAssetRulesAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> CreateAssetInterceptionAsync(
        CreateAssetInterceptionRuleRequest request,
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var rule = await rules.AddAssetRuleAsync(caller.TenantId, request, cancellationToken)
            .ConfigureAwait(false);
        return Results.Created($"/api/governance/asset-interception/{rule.Id}", rule);
    }

    private static async Task<IResult> DeleteAssetInterceptionAsync(
        Guid ruleId,
        HttpContext http,
        IInterceptionRuleStore rules,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var deleted = await rules.DeleteAssetRuleAsync(caller.TenantId, ruleId, cancellationToken)
            .ConfigureAwait(false);
        return deleted ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> ListLlmCallsAsync(
        Guid? engagementId,
        string? workerId,
        string? q,
        int? page,
        int? pageSize,
        HttpContext http,
        Trex.Application.Llm.ILlmRecordingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await catalog.SearchAsync(
            caller.TenantId,
            new Trex.Application.Llm.LlmRecordingQuery(
                engagementId, workerId, q, page ?? 1, pageSize ?? 20),
            cancellationToken));
    }

    private static async Task<IResult> GetLlmRecordingSummaryAsync(
        HttpContext http,
        Trex.Application.Llm.ILlmRecordingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await catalog.GetSummaryAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> ListFindingsAsync(
        string? q,
        Guid? engagementId,
        string? status,
        string? severity,
        int? page,
        int? pageSize,
        HttpContext http,
        IFindingCatalog catalog,
        CancellationToken cancellationToken)
    {
        FindingStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<FindingStatus>(status, true, out var value))
            {
                return Results.Problem(
                    title: "Unknown finding status.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            parsedStatus = value;
        }

        var caller = ApiCaller.From(http);
        var result = await catalog.SearchAsync(
            caller.TenantId,
            new FindingSearchQuery(
                q,
                engagementId,
                parsedStatus,
                severity,
                page ?? 1,
                pageSize ?? 20),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetFindingAsync(
        Guid findingId,
        HttpContext http,
        FindingService findings,
        IFindingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var finding = await findings.GetAsync(caller.TenantId, findingId, cancellationToken)
            .ConfigureAwait(false);
        if (finding is null)
        {
            return Results.NotFound();
        }

        var item = await catalog.FindListItemAsync(caller.TenantId, findingId, cancellationToken)
            .ConfigureAwait(false);
        if (item is null)
        {
            return Results.NotFound();
        }

        var transitions = await findings
            .ListTransitionsAsync(caller.TenantId, findingId, cancellationToken)
            .ConfigureAwait(false);
        var retests = await findings
            .ListRetestsAsync(caller.TenantId, findingId, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(new FindingDetailView(
            item,
            finding.Summary,
            finding.OriginalClaim,
            finding.CvssV4Vector,
            finding.SeveritySource.ToString(),
            finding.SeverityReviewedBy,
            finding.SourceKind.ToString(),
            finding.SourceReference,
            finding.CreatedBy,
            finding.CreatedAtUtc,
            finding.Evidence.Select(evidence => new FindingEvidenceView(
                evidence.EvidenceId,
                evidence.Direction.ToString(),
                evidence.Sha256)).ToArray(),
            transitions.Select(transition => new FindingTransitionView(
                transition.Id,
                transition.Kind.ToString(),
                transition.FromStatus.ToString(),
                transition.ToStatus.ToString(),
                transition.ActorId,
                transition.OccurredAtUtc,
                transition.Reason,
                transition.EvidenceReference,
                transition.Detail)).ToArray(),
            retests.Select(retest => new FindingRetestView(
                retest.Id,
                retest.Result.ToString(),
                retest.RetestedAtUtc,
                retest.RoeReference,
                retest.Method,
                retest.ToolVersion,
                retest.ActorId,
                retest.Notes,
                retest.Evidence?.EvidenceId)).ToArray()));
    }

    private static async Task<IResult> CreateFindingAsync(
        Guid id,
        CreateFindingRequest request,
        HttpContext http,
        EngagementService engagements,
        FindingService findings,
        IFindingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken)
                .ConfigureAwait(false) is null)
        {
            return Results.NotFound();
        }

        var finding = await findings.CreateAsync(
            new FindingDraft(
                caller.TenantId,
                id,
                request.Title,
                request.Summary,
                request.CvssV4Vector,
                request.CvssScore,
                request.CweId,
                request.AffectedHost,
                request.AffectedPort,
                request.SourceKind,
                request.SourceReference),
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken).ConfigureAwait(false);
        var item = await catalog.FindListItemAsync(
            caller.TenantId, finding.Id, cancellationToken).ConfigureAwait(false);
        return Results.Created($"/api/governance/findings/{finding.Id}", item);
    }

    private static async Task<IResult> ReviewFindingSeverityAsync(
        Guid findingId,
        ReviewFindingSeverityRequest request,
        HttpContext http,
        FindingService findings,
        IFindingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        await findings.ReviewSeverityAsync(
            caller.TenantId,
            findingId,
            request.CvssV4Vector,
            request.CvssScore,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken).ConfigureAwait(false);
        var item = await catalog.FindListItemAsync(
            caller.TenantId, findingId, cancellationToken).ConfigureAwait(false);
        return item is null ? Results.NotFound() : Results.Ok(item);
    }

    private static async Task<IResult> VerifyFindingAsync(
        Guid findingId,
        VerifyFindingRequest request,
        HttpContext http,
        FindingService findings,
        IFindingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        await findings.VerifyAsync(
            caller.TenantId,
            findingId,
            request.EvidenceId,
            request.Direction,
            request.Quote,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken).ConfigureAwait(false);
        var item = await catalog.FindListItemAsync(
            caller.TenantId, findingId, cancellationToken).ConfigureAwait(false);
        return item is null ? Results.NotFound() : Results.Ok(item);
    }

    private static async Task<IResult> ListFindingTransitionsAsync(
        Guid findingId,
        HttpContext http,
        FindingService findings,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var transitions = await findings
            .ListTransitionsAsync(caller.TenantId, findingId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(transitions.Select(transition => new FindingTransitionView(
            transition.Id,
            transition.Kind.ToString(),
            transition.FromStatus.ToString(),
            transition.ToStatus.ToString(),
            transition.ActorId,
            transition.OccurredAtUtc,
            transition.Reason,
            transition.EvidenceReference,
            transition.Detail)).ToArray());
    }

    private static async Task<IResult> ListFindingRetestsAsync(
        Guid findingId,
        HttpContext http,
        FindingService findings,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var retests = await findings
            .ListRetestsAsync(caller.TenantId, findingId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(retests.Select(retest => new FindingRetestView(
            retest.Id,
            retest.Result.ToString(),
            retest.RetestedAtUtc,
            retest.RoeReference,
            retest.Method,
            retest.ToolVersion,
            retest.ActorId,
            retest.Notes,
            retest.Evidence?.EvidenceId)).ToArray());
    }

    private static async Task<IResult> CreateFindingRetestAsync(
        Guid findingId,
        CreateFindingRetestRequest request,
        HttpContext http,
        FindingRetestService retests,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var retest = await retests.RetestAsync(
            caller.TenantId,
            findingId,
            new FindingRetestRequest(
                request.Result,
                request.Method,
                request.ToolVersion,
                request.ActionClass,
                request.EvidenceId,
                request.EvidenceDirection,
                request.Quote,
                request.Notes,
                request.ApprovalId),
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken).ConfigureAwait(false);
        return Results.Created(
            $"/api/governance/findings/{findingId}/retests/{retest.Id}",
            new FindingRetestView(
                retest.Id,
                retest.Result.ToString(),
                retest.RetestedAtUtc,
                retest.RoeReference,
                retest.Method,
                retest.ToolVersion,
                retest.ActorId,
                retest.Notes,
                retest.Evidence?.EvidenceId));
    }

    private static async Task<IResult> ListTestAssetsAsync(
        Guid id,
        HttpContext http,
        EngagementService engagements,
        GraphService graph,
        RoeService roe,
        Trex.Application.Scope.IScopeResolver resolver,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken)
                .ConfigureAwait(false) is null)
        {
            return Results.NotFound();
        }

        var snapshot = await graph.GetSnapshotAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        var coverage = await graph.GetCoverageAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        var approved = await roe.FindCurrentApprovedAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);

        var items = new List<TestAssetView>();
        foreach (var asset in snapshot.Assets)
        {
            var coverageStatus = coverage.Assets
                .FirstOrDefault(item => item.Id == asset.Id)?.Status
                ?? Trex.Domain.Graph.ExplorationCoverage.Unknown;
            var gate = "PendingTargetApproval";
            var host = asset.Value;
            var port = 443;
            if (asset.Type == Trex.Domain.Graph.AssetType.Endpoint)
            {
                if (Uri.TryCreate(asset.Value, UriKind.Absolute, out var endpointUri))
                {
                    host = endpointUri.Host;
                    port = endpointUri.Port;
                }
                else
                {
                    host = string.Empty;
                }
            }
            else if (asset.Type is not (Trex.Domain.Graph.AssetType.Host
                or Trex.Domain.Graph.AssetType.IpAddress))
            {
                host = string.Empty;
            }

            if (host.Length > 0 && approved is not null)
            {
                try
                {
                    var target = ScopeTarget.Create(host, port);
                    var isLiteral = IPAddress.TryParse(host, out var address);
                    IPAddress[] resolved;
                    if (isLiteral && address is not null)
                    {
                        resolved = [address];
                    }
                    else
                    {
                        resolved = await ResolveForBadgeAsync(resolver, host, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    var denied = ScopeMatcher.Match(approved.DenyRules, target, resolved) is not null;
                    var allowed = ScopeMatcher.Match(approved.AllowRules, target, resolved) is not null;
                    gate = denied || coverageStatus == Trex.Domain.Graph.ExplorationCoverage.Denied
                        ? "Denied"
                        : allowed
                            ? (resolved.Length == 0 && !isLiteral ? "NameLevelCheck" : "Authorized")
                            : "PendingTargetApproval";
                }
                catch (ArgumentException)
                {
                    gate = "PendingTargetApproval";
                }
            }
            else if (coverageStatus == Trex.Domain.Graph.ExplorationCoverage.Denied)
            {
                gate = "Denied";
            }

            items.Add(new TestAssetView(
                asset.Id,
                asset.Value,
                asset.Type.ToString(),
                gate,
                coverageStatus.ToString(),
                asset.DiscoveredAtUtc));
        }

        return Results.Ok(items);
    }

    private static async Task<IResult> ListEngagementRetestsAsync(
        Guid id,
        HttpContext http,
        IFindingCatalog catalog,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await catalog.ListRetestsForEngagementAsync(
            caller.TenantId, id, cancellationToken));
    }

    private static async Task<IResult> ListCredentialsAsync(
        Guid id,
        HttpContext http,
        ICredentialStore credentials,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await credentials.ListAsync(
            caller.TenantId, id, cancellationToken));
    }

    private static async Task<IResult> StoreCredentialAsync(
        Guid id,
        StoreCredentialRequest request,
        HttpContext http,
        EngagementService engagements,
        ICredentialStore credentials,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken)
                .ConfigureAwait(false) is null)
        {
            return Results.NotFound();
        }

        var stored = await credentials.StoreAsync(
            caller.TenantId,
            request with { EngagementId = id },
            cancellationToken).ConfigureAwait(false);
        return Results.Created($"/api/governance/credentials/{stored.Id}", stored);
    }

    private static async Task<IResult> RevealCredentialAsync(
        Guid credentialId,
        HttpContext http,
        ICredentialStore credentials,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (http.Items[Trex.Api.Identity.IdentityEndpoints.UserItemKey]
            is not Trex.Application.Identity.AuthenticatedUser user
            || !user.Has(Trex.Application.Identity.Capability.ReadRawEvidence))
        {
            return Results.Problem(
                title: "Credential reveal requires an authenticated ReadRawEvidence capability.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var plaintext = await credentials.RevealAsync(
            caller.TenantId, credentialId, cancellationToken).ConfigureAwait(false);
        if (plaintext is null)
        {
            return Results.NotFound();
        }

        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = caller.TenantId,
                ActorId = user.Subject,
                ActorCategory = AuditActorCategory.Human,
                Action = "credential.revealed",
                OccurredAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = AuditOutcome.Allowed,
                Reason = $"Operator revealed credential {credentialId:D}."
            },
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { secret = plaintext });
    }

    private static async Task<IResult> ListApprovalHistoryAsync(
        Guid id,
        HttpContext http,
        ApprovalService approvals,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var items = await approvals.ListForEngagementAsync(
            caller.TenantId, id, cancellationToken).ConfigureAwait(false);
        return Results.Ok(items.Select(GovernanceMapper.ToSummary).ToArray());
    }

    private static async Task<IResult> BroadcastAsync(
        Guid id,
        string? after,
        int? limit,
        HttpContext http,
        AuditService audit,
        IPlanRepository plans,
        ITraceRepository traces,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var pageSize = Math.Clamp(limit ?? 100, 1, 200);
        var cursor = DateTimeOffset.UtcNow.UtcTicks;
        if (!string.IsNullOrWhiteSpace(after)
            && long.TryParse(after, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            cursor = parsed;
        }

        var items = new List<BroadcastItem>();
        var auditEntries = await audit
            .ReadAsync(caller.TenantId, id.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        items.AddRange(auditEntries.Select(entry => new BroadcastItem(
            $"audit:{entry.Sequence}",
            "audit",
            entry.Action,
            entry.Reason ?? entry.Outcome.ToString(),
            entry.ActorId,
            entry.OccurredAtUtc)));

        var intents = await plans.ListIntentsAsync(caller.TenantId, id, cancellationToken)
            .ConfigureAwait(false);
        items.AddRange(intents.Select(intent => new BroadcastItem(
            $"intent:{intent.Id:D}",
            "intent",
            $"{intent.Kind} {intent.ActionName ?? intent.Goal}",
            $"{intent.Status} · {intent.TargetHost ?? "no target"}"
                + (intent.TargetPort is null ? string.Empty : $":{intent.TargetPort}"),
            intent.ClaimedBy,
            intent.UpdatedAtUtc)));

        var tracePage = await traces.SearchAsync(
            caller.TenantId,
            id,
            new TraceSearchQuery(Limit: pageSize),
            pageSize,
            cancellationToken).ConfigureAwait(false);
        items.AddRange(tracePage.Items.Select(trace => new BroadcastItem(
            $"trace:{trace.Id:D}",
            "trace",
            $"{trace.Source} {trace.ToolName ?? trace.WorkerId}",
            Excerpt(trace.Content, 220),
            trace.WorkerId,
            trace.CreatedAtUtc)));

        var page = items
            .Where(item => item.OccurredAtUtc.UtcTicks < cursor)
            .OrderByDescending(item => item.OccurredAtUtc)
            .Take(pageSize)
            .ToArray();
        var nextCursor = page.Length == pageSize
            ? page[^1].OccurredAtUtc.UtcTicks.ToString(CultureInfo.InvariantCulture)
            : null;
        return Results.Ok(new BroadcastPage(page, nextCursor));
    }

    private static string Excerpt(string content, int maxLength)
    {
        if (content.Length <= maxLength)
        {
            return content;
        }

        return content[..maxLength] + "…";
    }

    private static async Task<IResult> ReportPreviewAsync(
        Guid id,
        HttpContext http,
        ReportService reports,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var model = await reports.BuildModelAsync(
            ResolveUser(http, caller), caller.TenantId, id, cancellationToken).ConfigureAwait(false);
        return Results.Ok(model);
    }

    private static async Task<IResult> ReportDownloadAsync(
        Guid id,
        string? format,
        HttpContext http,
        ReportService reports,
        CancellationToken cancellationToken)
    {
        var parsed = format?.ToLowerInvariant() switch
        {
            "html" => ReportFormat.Html,
            "pdf" => ReportFormat.Pdf,
            _ => ReportFormat.Markdown
        };
        var caller = ApiCaller.From(http);
        var document = await reports.GenerateAsync(
            ResolveUser(http, caller), caller.TenantId, id, parsed, cancellationToken)
            .ConfigureAwait(false);
        return Results.File(document.Content, document.ContentType, document.FileName);
    }

    private static async Task<EngagementDetailView?> BuildDetailAsync(
        Guid id,
        HttpContext http,
        EngagementService engagements,
        RoeService roe,
        ActionPolicyService policies,
        ApprovalService approvals,
        KillSwitchService killSwitch,
        TemplateService templates,
        IEngagementWorkspaceService workspace,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var engagement = await engagements.FindAsync(caller.TenantId, id, cancellationToken);
        if (engagement is null)
        {
            return null;
        }

        var approved = await roe.FindCurrentApprovedAsync(caller.TenantId, id, cancellationToken);
        var policy = await policies.FindAsync(caller.TenantId, id, cancellationToken);
        var engagementStop = await killSwitch.GetStateAsync(
            caller.TenantId, StopScope.Engagement, id, cancellationToken);
        var globalStop = await killSwitch.GetStateAsync(
            StopState.GlobalTenantId, StopScope.Global, Guid.Empty, cancellationToken);
        var stop = engagementStop?.IsStopped == true
            ? engagementStop
            : globalStop?.IsStopped == true
                ? globalStop
                : null;
        var pending = await approvals.ListPendingAsync(caller.TenantId, id, cancellationToken);
        var targetUrl = await workspace.GetTargetUrlAsync(caller.TenantId, id, cancellationToken);
        BudgetSummary? budget = null;
        if (engagement.TemplateId is not null)
        {
            var template = await templates.FindAsync(caller.TenantId, engagement.TemplateId.Value, cancellationToken);
            if (template?.Budget is not null)
            {
                budget = new BudgetSummary(
                    template.Budget.MaxActions,
                    template.Budget.MaxTokens,
                    (int)template.Budget.MaxDuration.TotalSeconds);
            }
        }

        return GovernanceMapper.ToDetail(
            engagement, approved, policy, budget, stop, pending, targetUrl);
    }
}