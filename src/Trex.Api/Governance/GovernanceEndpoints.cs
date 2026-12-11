using Trex.Application.Agent;
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Agent;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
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
        group.MapPost("/engagements", CreateEngagementAsync);

        group.MapPost("/engagements/{id:guid}/submit", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.SubmitForApproval, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/return-for-changes", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.ReturnForChanges, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/approve", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Approve, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/start", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Start, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/pause", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Pause, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/resume", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Resume, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/complete", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Complete, request, engagements, roe, clock));

        group.MapPost("/engagements/{id:guid}/abort", (
                Guid id, TransitionRequest request, HttpContext http,
                EngagementService engagements, RoeService roe, IClock clock) =>
            TransitionAsync(http, id, EngagementTransitionKind.Abort, request, engagements, roe, clock));

        group.MapGet("/engagements/{id:guid}/roe", ListRoeAsync);
        group.MapPost("/engagements/{id:guid}/roe", CreateRoeAsync);
        group.MapPost("/engagements/{id:guid}/roe/{version:int}/approve", ApproveRoeAsync);

        group.MapGet("/engagements/{id:guid}/policy", GetPolicyAsync);
        group.MapPut("/engagements/{id:guid}/policy", ConfigurePolicyAsync);

        group.MapGet("/engagements/{id:guid}/approvals", ListApprovalsAsync);
        group.MapPost("/engagements/{id:guid}/approvals", CreateApprovalAsync);
        group.MapPost("/approvals/{approvalId:guid}/approve", ApproveApprovalAsync);
        group.MapPost("/approvals/{approvalId:guid}/deny", DenyApprovalAsync);

        group.MapPost("/engagements/{id:guid}/stop", StopEngagementAsync);
        group.MapPost("/engagements/{id:guid}/clear-stop", ClearEngagementStopAsync);
        group.MapPost("/stop/global", StopGlobalAsync);
        group.MapPost("/clear-global-stop", ClearGlobalStopAsync);

        group.MapGet("/engagements/{id:guid}/audit", ListAuditAsync);
        group.MapPost("/engagements/{id:guid}/scope/evaluate", EvaluateScopeAsync);
        group.MapGet("/templates", ListTemplatesAsync);
        group.MapGet("/engagements/{id:guid}/traces", SearchTracesAsync);
        group.MapGet("/engagements/{id:guid}/traces/{traceId:guid}", GetTraceAsync);
        group.MapGet("/engagements/{id:guid}/graph", GetGraphAsync);
        group.MapGet("/engagements/{id:guid}/coverage", GetCoverageAsync);
        group.MapGet("/engagements/{id:guid}/intents", ListIntentsAsync);

        return endpoints;
    }

    private static async Task<IResult> ListEngagementsAsync(
        HttpContext http,
        EngagementService engagements,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var items = await engagements.ListAsync(caller.TenantId, cancellationToken);
        return Results.Ok(items.Select(GovernanceMapper.ToListItem).ToArray());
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
        CancellationToken cancellationToken)
    {
        var detail = await BuildDetailAsync(
            id, http, engagements, roe, policies, approvals, killSwitch, templates, cancellationToken);
        return detail is null ? Results.NotFound() : Results.Ok(detail);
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
        IClock clock)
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

        return Results.Ok(GovernanceMapper.ToListItem(engagement));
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

    private static async Task<EngagementDetailView?> BuildDetailAsync(
        Guid id,
        HttpContext http,
        EngagementService engagements,
        RoeService roe,
        ActionPolicyService policies,
        ApprovalService approvals,
        KillSwitchService killSwitch,
        TemplateService templates,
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

        return GovernanceMapper.ToDetail(engagement, approved, policy, budget, stop, pending);
    }
}