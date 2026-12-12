using Trex.Api.Identity;
namespace Trex.Api.Governance;

/// <summary>Requires a caller identity for governance endpoints and stores it server-side.</summary>
internal sealed class ActorEndpointFilter(IConfiguration configuration) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        ApiCaller? caller = null;
        if (context.HttpContext.Items[IdentityEndpoints.UserItemKey]
            is Application.Identity.AuthenticatedUser user)
        {
            caller = new ApiCaller(user.TenantId, user.Actor);
        }

        if (caller is null
            && configuration.GetValue("Auth:AllowHeaderFallback", defaultValue: false))
        {
            caller = ApiCaller.TryRead(context.HttpContext);
        }

        if (caller is null)
        {
            return Results.Problem(
                title: "Caller identity is required.",
                detail: $"Sign in or provide a non-empty {ApiCaller.ActorHeader} header.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        context.HttpContext.Items[ApiCaller.ItemKey] = caller;
        return await next(context).ConfigureAwait(false);
    }
}