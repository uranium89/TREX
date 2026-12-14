using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Identity;
using Trex.Application.Llm;

namespace Trex.Api.Llm;

public static class LlmAdminEndpoints
{
    public static void MapLlmAdminEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var system = app.MapGroup("/api/system/llm").AddEndpointFilter<ActorEndpointFilter>();
        system.MapGet("/profiles", ListAsync);
        system.MapPost("/profiles", CreateAsync);
        system.MapPut("/profiles/{id:guid}", UpdateAsync);
        system.MapPost("/profiles/{id:guid}/activate", ActivateAsync);
        system.MapDelete("/profiles/{id:guid}", DeleteAsync);
        system.MapGet("/retry-policy", GetRetryAsync);
        system.MapPut("/retry-policy", SetRetryAsync);
        system.MapGet("/pi/status", GetPiStatusAsync);

        var governance = app.MapGroup("/api/governance").AddEndpointFilter<ActorEndpointFilter>();
        governance.MapGet("/engagements/{id:guid}/llm", GetEngagementAsync);
        governance.MapPut("/engagements/{id:guid}/llm", SetEngagementAsync);
    }

    private static async Task<IResult> ListAsync(
        HttpContext http, ILlmAdminService service, CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await service.ListProfilesAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> CreateAsync(
        CreateLlmProfileRequest request,
        HttpContext http,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var profile = await service.CreateProfileAsync(caller.TenantId, request, cancellationToken);
        return Results.Created($"/api/system/llm/profiles/{profile.Id}", profile);
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        CreateLlmProfileRequest request,
        HttpContext http,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var profile = await service.UpdateProfileAsync(caller.TenantId, id, request, cancellationToken);
        return profile is null ? Results.NotFound() : Results.Ok(profile);
    }

    private static async Task<IResult> ActivateAsync(
        Guid id,
        HttpContext http,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var profile = await service.ActivateProfileAsync(caller.TenantId, id, cancellationToken);
        return profile is null ? Results.NotFound() : Results.Ok(profile);
    }

    private static async Task<IResult> DeleteAsync(
        Guid id,
        HttpContext http,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        return await service.DeleteProfileAsync(caller.TenantId, id, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound();
    }

    private static async Task<IResult> GetRetryAsync(
        HttpContext http, ILlmAdminService service, CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await service.GetRetryPolicyAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> GetPiStatusAsync(
        IPiBridgeAdminClient client,
        CancellationToken cancellationToken) =>
        Results.Ok(await client.GetStatusAsync(cancellationToken));

    private static async Task<IResult> SetRetryAsync(
        LlmRetryPolicyView policy,
        HttpContext http,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        return Results.Ok(await service.SetRetryPolicyAsync(caller.TenantId, policy, cancellationToken));
    }

    private static async Task<IResult> GetEngagementAsync(
        Guid id,
        HttpContext http,
        EngagementService engagements,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        return Results.Ok(await service.GetEngagementLlmAsync(caller.TenantId, id, cancellationToken)
            ?? new EngagementLlmView(id, [], false));
    }

    private static async Task<IResult> SetEngagementAsync(
        Guid id,
        EngagementLlmView view,
        HttpContext http,
        EngagementService engagements,
        ILlmAdminService service,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        if (await engagements.FindAsync(caller.TenantId, id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        return Results.Ok(await service.SetEngagementLlmAsync(
            caller.TenantId, id, view with { EngagementId = id }, cancellationToken));
    }

    private static IResult? DenyMutations(HttpContext http)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return null;
        }

        return user.Has(Capability.ManageIntegrations)
            ? null
            : Results.Problem(
                title: "LLM profile mutations require ManageIntegrations.",
                statusCode: StatusCodes.Status403Forbidden);
    }
}