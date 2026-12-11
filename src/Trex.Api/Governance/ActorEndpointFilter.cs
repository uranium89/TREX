namespace Trex.Api.Governance;

/// <summary>Requires a caller identity for governance endpoints and stores it server-side.</summary>
internal sealed class ActorEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var caller = ApiCaller.TryRead(context.HttpContext);
        if (caller is null)
        {
            return Results.Problem(
                title: "Caller identity is required.",
                detail: $"Provide a non-empty {ApiCaller.ActorHeader} header.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        context.HttpContext.Items[ApiCaller.ItemKey] = caller;
        return await next(context).ConfigureAwait(false);
    }
}