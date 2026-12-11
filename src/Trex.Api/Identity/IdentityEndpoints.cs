using Trex.Application.Identity;

using SessionOptions = Trex.Application.Identity.SessionOptions;

namespace Trex.Api.Identity;

public sealed record OidcExchangeRequest(string IdToken);

public static class IdentityEndpoints
{
    public const string UserItemKey = "trex.identity.user";

    public static void MapIdentityEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(
            "/auth/oidc/exchange",
            async (
                OidcExchangeRequest request,
                IOidcTokenValidator validator,
                SessionService sessions,
                HttpContext context,
                SessionOptions options,
                IHostEnvironment environment) =>
            {
                if (string.IsNullOrWhiteSpace(request.IdToken))
                {
                    return Results.Problem(
                        title: "An ID token is required.",
                        statusCode: StatusCodes.Status400BadRequest);
                }

                AuthenticatedUser user;
                try
                {
                    user = await validator.ValidateAsync(request.IdToken, context.RequestAborted);
                }
                catch (OidcValidationException exception)
                {
                    return Results.Problem(
                        title: "OIDC token validation failed.",
                        detail: exception.Message,
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                var ticket = await sessions.CreateAsync(user, context.RequestAborted);
                context.Response.Cookies.Append(
                    options.CookieName,
                    ticket.Token,
                    new CookieOptions
                    {
                        HttpOnly = true,
                        Secure = !environment.IsDevelopment() && !environment.IsEnvironment("Testing"),
                        SameSite = SameSiteMode.Lax,
                        Path = "/",
                        Expires = ticket.Session.ExpiresAtUtc,
                        IsEssential = true
                    });

                return Results.Ok(new
                {
                    subject = user.Subject,
                    tenantId = user.TenantId,
                    roles = user.Roles.Select(role => role.ToString()),
                    capabilities = user.Permissions.Select(capability => capability.ToString()),
                    expiresAtUtc = ticket.Session.ExpiresAtUtc
                });
            });

        app.MapPost(
            "/auth/logout",
            async (HttpContext context, SessionService sessions, SessionOptions options) =>
            {
                var token = context.Request.Cookies[options.CookieName];
                if (!string.IsNullOrWhiteSpace(token))
                {
                    await sessions.RevokeAsync(token, context.RequestAborted);
                }

                context.Response.Cookies.Delete(options.CookieName, new CookieOptions { Path = "/" });
                return Results.NoContent();
            });

        app.MapGet(
            "/auth/me",
            (HttpContext context) =>
            {
                if (context.Items[UserItemKey] is not AuthenticatedUser user)
                {
                    return Results.Problem(
                        title: "Authentication is required.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                return Results.Ok(new
                {
                    subject = user.Subject,
                    tenantId = user.TenantId,
                    roles = user.Roles.Select(role => role.ToString()),
                    capabilities = user.Permissions.Select(capability => capability.ToString())
                });
            });

        app.MapGet(
                "/api/identity/admin",
                (HttpContext context) => Results.Ok(new
                {
                    message = "Administrative identity access.",
                    subject = ((AuthenticatedUser)context.Items[UserItemKey]!).Subject
                }))
            .AddEndpointFilter(new CapabilityEndpointFilter(Capability.ManageTenants));
    }
}

public sealed class CapabilityEndpointFilter(Capability capability) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        if (context.HttpContext.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return Results.Problem(
                title: "Authentication is required.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        try
        {
            new RbacAuthorizationService().EnsurePermission(user, capability);
        }
        catch (AuthorizationDeniedException exception)
        {
            return Results.Problem(
                title: "The caller lacks the required capability.",
                detail: exception.Message,
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context).ConfigureAwait(false);
    }
}

public sealed class IdentitySessionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        SessionService sessions,
        SessionOptions options)
    {
        var token = context.Request.Cookies[options.CookieName];
        if (!string.IsNullOrWhiteSpace(token))
        {
            var user = await sessions.ValidateAsync(token, context.RequestAborted);
            if (user is not null)
            {
                context.Items[IdentityEndpoints.UserItemKey] = user;
            }
        }

        await next(context).ConfigureAwait(false);
    }
}

public sealed class UnavailableOidcTokenValidator : IOidcTokenValidator
{
    public Task<AuthenticatedUser> ValidateAsync(
        string idToken,
        CancellationToken cancellationToken = default) =>
        throw new OidcValidationException("OIDC is not configured for this deployment.");
}