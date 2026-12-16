using Microsoft.Extensions.DependencyInjection;

using System.Globalization;

using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;

using SessionOptions = Trex.Application.Identity.SessionOptions;

namespace Trex.Api.Identity;

public sealed record OidcExchangeRequest(string IdToken);

public sealed record AccountLoginRequest(string Email, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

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
                LoginAttemptLimiter limiter,
                AuditService audit,
                IClock clock,
                HttpContext context,
                SessionOptions options,
                IHostEnvironment environment) =>
            {
                if (!limiter.TryAcquire(
                        "oidc",
                        context.Connection.RemoteIpAddress?.ToString(),
                        account: null,
                        out var retryAfter))
                {
                    context.Response.Headers.RetryAfter =
                        Math.Ceiling(Math.Max(1, retryAfter.TotalSeconds)).ToString("0", CultureInfo.InvariantCulture);
                    return Results.Problem(
                        title: "Too many token exchange attempts. Try again later.",
                        statusCode: StatusCodes.Status429TooManyRequests);
                }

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
                catch (OidcValidationException)
                {
                    return Results.Problem(
                        title: "OIDC token validation failed.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                await RevokePresentedSessionAsync(context, sessions, options);
                var ticket = await sessions.CreateAsync(user, context.RequestAborted);
                await audit.AppendAsync(
                    new AuditEntryDraft
                    {
                        TenantId = user.TenantId,
                        ActorId = user.Subject,
                        ActorCategory = AuditActorCategory.Human,
                        Action = "auth.oidc.exchange",
                        OccurredAtUtc = clock.UtcNow,
                        CorrelationId = Guid.NewGuid().ToString("N"),
                        Outcome = AuditOutcome.Allowed,
                        Reason = "OIDC ID token exchanged for a session."
                    },
                    context.RequestAborted);
                AppendSessionCookie(context, ticket, options, environment);

                return Results.Ok(ToSessionPayload(user, ticket));
            });

        app.MapPost(
            "/auth/accounts/login",
            async (
                AccountLoginRequest request,
                AccountService accounts,
                SessionService sessions,
                LoginAttemptLimiter limiter,
                HttpContext context,
                SessionOptions options,
                IHostEnvironment environment,
                IConfiguration configuration,
                IClock clock) =>
            {
                if (!configuration.GetValue("Auth:LocalAccountsEnabled", true))
                {
                    return Results.Problem(
                        title: "Local account login is disabled for this deployment.",
                        statusCode: StatusCodes.Status404NotFound);
                }

                if (string.IsNullOrWhiteSpace(request.Email)
                    || string.IsNullOrWhiteSpace(request.Password))
                {
                    return Results.Problem(
                        title: "Invalid email or password.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                if (!limiter.TryAcquire(
                        "login",
                        context.Connection.RemoteIpAddress?.ToString(),
                        request.Email,
                        out var retryAfter))
                {
                    context.Response.Headers.RetryAfter =
                        Math.Ceiling(Math.Max(1, retryAfter.TotalSeconds)).ToString("0", CultureInfo.InvariantCulture);
                    return Results.Problem(
                        title: "Too many login attempts. Try again later.",
                        statusCode: StatusCodes.Status429TooManyRequests);
                }

                try
                {
                    var account = await accounts.VerifyCredentialsAsync(
                        request.Email, request.Password, clock.UtcNow, context.RequestAborted);
                    var user = AuthenticatedUser.Create(
                        account.Id.ToString("D"),
                        account.TenantId,
                        account.Roles,
                        account.DisplayName);
                    await RevokePresentedSessionAsync(context, sessions, options);
                    var ticket = await sessions.CreateAsync(user, context.RequestAborted);
                    AppendSessionCookie(context, ticket, options, environment);
                    return Results.Ok(ToSessionPayload(user, ticket));
                }
                catch (InvalidCredentialsException)
                {
                    return Results.Problem(
                        title: "Invalid email or password.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }
            });

        app.MapPost(
            "/auth/accounts/change-password",
            async (
                ChangePasswordRequest request,
                HttpContext context,
                AccountService accounts,
                SessionService sessions,
                LoginAttemptLimiter limiter,
                SessionOptions options,
                IHostEnvironment environment) =>
            {
                if (context.Items[UserItemKey] is not AuthenticatedUser user
                    || !Guid.TryParse(user.Subject, out var accountId))
                {
                    return Results.Problem(
                        title: "Authentication is required.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                if (!limiter.TryAcquire(
                        "login",
                        context.Connection.RemoteIpAddress?.ToString(),
                        $"change-password:{user.Subject}",
                        out var retryAfter))
                {
                    context.Response.Headers.RetryAfter =
                        Math.Ceiling(Math.Max(1, retryAfter.TotalSeconds)).ToString("0", CultureInfo.InvariantCulture);
                    return Results.Problem(
                        title: "Too many password change attempts. Try again later.",
                        statusCode: StatusCodes.Status429TooManyRequests);
                }

                try
                {
                    await accounts.ChangePasswordAsync(
                        user.TenantId,
                        accountId,
                        request.CurrentPassword,
                        request.NewPassword,
                        user.Actor,
                        Guid.NewGuid().ToString("N"),
                        context.RequestAborted);
                    var account = await accounts.FindAsync(
                        user.TenantId, accountId, context.RequestAborted);
                    if (account is null)
                    {
                        return Results.Problem(
                            title: "Authentication is required.",
                            statusCode: StatusCodes.Status401Unauthorized);
                    }

                    var refreshed = AuthenticatedUser.Create(
                        account.Id.ToString("D"),
                        account.TenantId,
                        account.Roles,
                        account.DisplayName);
                    var ticket = await sessions.CreateAsync(refreshed, context.RequestAborted);
                    AppendSessionCookie(context, ticket, options, environment);
                    return Results.NoContent();
                }
                catch (InvalidCredentialsException)
                {
                    return Results.Problem(
                        title: "Current password is invalid.",
                        statusCode: StatusCodes.Status400BadRequest);
                }
                catch (PasswordPolicyException exception)
                {
                    return Results.ValidationProblem(
                        exception.Errors.ToDictionary(error => "password", error => new[] { error }));
                }
            });

        app.MapPost(
            "/auth/accounts/reset-password",
            async (ResetPasswordRequest request, AccountService accounts, HttpContext context) =>
            {
                if (string.IsNullOrWhiteSpace(request.Token)
                    || string.IsNullOrWhiteSpace(request.NewPassword))
                {
                    return Results.Problem(
                        title: "Invalid or expired reset token.",
                        statusCode: StatusCodes.Status400BadRequest);
                }

                try
                {
                    await accounts.ResetPasswordAsync(
                        request.Token,
                        request.NewPassword,
                        new Trex.Application.Engagements.ActorContext(
                            "anonymous-reset", Trex.Domain.Audit.AuditActorCategory.Human),
                        Guid.NewGuid().ToString("N"),
                        context.RequestAborted);
                    return Results.NoContent();
                }
                catch (InvalidResetTokenException)
                {
                    return Results.Problem(
                        title: "Invalid or expired reset token.",
                        statusCode: StatusCodes.Status400BadRequest);
                }
                catch (PasswordPolicyException exception)
                {
                    return Results.ValidationProblem(
                        exception.Errors.ToDictionary(error => "password", error => new[] { error }));
                }
            });

        app.MapPost(
            "/auth/logout",
            async (
                HttpContext context,
                SessionService sessions,
                AuditService audit,
                IClock clock,
                SessionOptions options) =>
            {
                var user = context.Items[UserItemKey] as AuthenticatedUser;
                var token = context.Request.Cookies[options.CookieName];
                if (!string.IsNullOrWhiteSpace(token))
                {
                    await sessions.RevokeAsync(token, context.RequestAborted);
                }

                if (user is not null)
                {
                    await audit.AppendAsync(
                        new AuditEntryDraft
                        {
                            TenantId = user.TenantId,
                            ActorId = user.Subject,
                            ActorCategory = AuditActorCategory.Human,
                            Action = "auth.logout",
                            OccurredAtUtc = clock.UtcNow,
                            CorrelationId = Guid.NewGuid().ToString("N"),
                            Outcome = AuditOutcome.Allowed,
                            Reason = "Session signed out."
                        },
                        context.RequestAborted);
                }

                context.Response.Cookies.Delete(options.CookieName, new CookieOptions { Path = "/" });
                return Results.NoContent();
            });

        app.MapGet(
                "/auth/config",
                (IConfiguration configuration) => Results.Ok(new
                {
                    localAccountsEnabled = configuration.GetValue("Auth:LocalAccountsEnabled", true),
                    oidcEnabled = !string.IsNullOrWhiteSpace(configuration["Oidc:Authority"]),
                    headerFallbackEnabled = configuration.GetValue("Auth:AllowHeaderFallback", false)
                }))
            .AllowAnonymous();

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

    private static async Task RevokePresentedSessionAsync(
        HttpContext context,
        SessionService sessions,
        SessionOptions options)
    {
        var presented = context.Request.Cookies[options.CookieName];
        if (!string.IsNullOrWhiteSpace(presented))
        {
            await sessions.RevokeAsync(presented, context.RequestAborted);
        }
    }

    private static void AppendSessionCookie(
        HttpContext context,
        SessionTicket ticket,
        SessionOptions options,
        IHostEnvironment environment) =>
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

    private static object ToSessionPayload(AuthenticatedUser user, SessionTicket ticket) => new
    {
        subject = user.Subject,
        tenantId = user.TenantId,
        roles = user.Roles.Select(role => role.ToString()),
        capabilities = user.Permissions.Select(capability => capability.ToString()),
        expiresAtUtc = ticket.Session.ExpiresAtUtc
    };
}

public sealed class CapabilityEndpointFilter(Capability capability) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        if (context.HttpContext.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            // The development header fallback has no role model; it is never enabled on an
            // exposed deployment and the caller still has to be a real header identity.
            var configuration =
                context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            if (configuration.GetValue("Auth:AllowHeaderFallback", false)
                && Trex.Api.Governance.ApiCaller.TryRead(context.HttpContext) is not null)
            {
                return await next(context);
            }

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

/// <summary>Adds a capability requirement to one route.</summary>
public static class CapabilityRouteExtensions
{
    public static RouteHandlerBuilder RequireCapability(
        this RouteHandlerBuilder builder,
        Capability capability)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter(new CapabilityEndpointFilter(capability));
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