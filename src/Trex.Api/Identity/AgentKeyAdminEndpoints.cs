using Trex.Application.Identity;

namespace Trex.Api.Identity;

public static class AgentKeyAdminEndpoints
{
    public static void MapAgentKeyAdminEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/identity/agent-keys")
            .AddEndpointFilter(new CapabilityEndpointFilter(Capability.ManageIntegrations));

        group.MapGet("/", ListAsync);
        group.MapPost("/", CreateAsync);
        group.MapPost("/{id:guid}/rotate", RotateAsync);
        group.MapPost("/{id:guid}/revoke", RevokeAsync);
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        ApiKeyService keys,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        var items = await keys.ListAsync(user.TenantId, cancellationToken);
        return Results.Ok(items.Select(ToSummary).ToArray());
    }

    private static async Task<IResult> CreateAsync(
        CreateAgentKeyRequest request,
        HttpContext context,
        ApiKeyService keys,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        try
        {
            var created = await keys.CreateAsync(
                user.TenantId,
                request.Name,
                request.Capabilities.ToHashSet(),
                request.ExpiresAtUtc,
                user.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken);
            return Results.Created($"/api/identity/agent-keys/{created.Id}", created);
        }
        catch (ArgumentException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static async Task<IResult> RotateAsync(
        Guid id,
        HttpContext context,
        ApiKeyService keys,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        try
        {
            var rotated = await keys.RotateAsync(
                user.TenantId, id, user.Actor, Guid.NewGuid().ToString("N"), cancellationToken);
            return Results.Ok(rotated);
        }
        catch (AgentKeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (AgentKeyStateException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> RevokeAsync(
        Guid id,
        HttpContext context,
        ApiKeyService keys,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        try
        {
            await keys.RevokeAsync(
                user.TenantId, id, user.Actor, Guid.NewGuid().ToString("N"), cancellationToken);
            return Results.NoContent();
        }
        catch (AgentKeyNotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static ApiKeySummary ToSummary(ApiKeyCredential credential) => new(
        credential.Id,
        credential.Name,
        credential.Capabilities.Select(capability => capability.ToString()).Order().ToArray(),
        credential.CreatedAtUtc,
        credential.ExpiresAtUtc,
        credential.RevokedAtUtc,
        credential.LastUsedAtUtc);

    private static AuthenticatedUser User(HttpContext context) =>
        context.Items[IdentityEndpoints.UserItemKey] as AuthenticatedUser
        ?? throw new InvalidOperationException("ManageIntegrations filter did not establish a user.");
}