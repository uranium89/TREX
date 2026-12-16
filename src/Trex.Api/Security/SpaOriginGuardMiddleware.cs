using Microsoft.AspNetCore.Mvc;

using SessionOptions = Trex.Application.Identity.SessionOptions;

namespace Trex.Api.Security;

/// <summary>Reads the allowlisted SPA origins from <c>Cors:AllowedOrigins</c> configuration.</summary>
public static class SpaCorsOrigins
{
    /// <summary>
    /// Returns the configured origins, accepting both an array setting and a
    /// comma-separated string (for example from a single environment variable).
    /// Entries are trimmed of trailing slashes; an empty configuration fails closed.
    /// </summary>
    public static IReadOnlyList<string> GetAllowedOrigins(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var entries = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        var origins = new List<string>();
        foreach (var entry in entries)
        {
            foreach (var part in entry.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var origin = part.Trim().TrimEnd('/');
                if (origin.Length > 0 && !origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
                {
                    origins.Add(origin);
                }
            }
        }

        return origins;
    }
}

/// <summary>
/// CSRF origin guard for cookie-authenticated browser mutations from the decoupled SPA.
/// State-changing requests that carry the <c>trex_session</c> cookie must originate from
/// the API host itself or from an explicitly allowlisted <c>Cors:AllowedOrigins</c> entry.
/// The API host check compares host and port only: behind a TLS-terminating proxy Kestrel
/// sees <c>http</c> while the browser sends an <c>https</c> origin. Bearer-authenticated
/// machine requests (including <c>/mcp</c>) carry no session cookie and are therefore
/// exempt. See ADR 0046.
/// </summary>
public sealed class SpaOriginGuardMiddleware(
    RequestDelegate next,
    IConfiguration configuration,
    IHostEnvironment environment,
    SessionOptions options)
{
    private static readonly string[] UnsafeMethods = ["POST", "PUT", "PATCH", "DELETE"];

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsGuardedRequest(context))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var allowedOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var configured in SpaCorsOrigins.GetAllowedOrigins(configuration))
        {
            allowedOrigins.Add(NormalizeOrigin(configured));
        }

        var requestAuthority = context.Request.Host.Value?.Trim() ?? string.Empty;
        var candidate = ReadCandidateOrigin(context);
        if (candidate is null)
        {
            if (EnforceOriginOnCookieMutations())
            {
                await RejectAsync(
                    context,
                    "Requests with a session cookie must include an Origin or Referer header.")
                    .ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
            return;
        }

        if (!allowedOrigins.Contains(NormalizeOrigin(candidate))
            && !IsSameAuthority(candidate, requestAuthority))
        {
            await RejectAsync(
                context,
                "The request origin is not allowlisted for this API.")
                .ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    private bool IsGuardedRequest(HttpContext context)
    {
        if (!UnsafeMethods.Contains(context.Request.Method, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (context.Request.Path.StartsWithSegments("/mcp"))
        {
            return false;
        }

        // Only ambient cookie credentials need CSRF protection; a bearer header does not
        // exempt a request that also carries the session cookie.
        return !string.IsNullOrWhiteSpace(context.Request.Cookies[options.CookieName]);
    }

    private bool EnforceOriginOnCookieMutations() =>
        configuration.GetValue<bool?>("Auth:EnforceOriginOnCookieMutations")
        ?? (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"));

    private static string? ReadCandidateOrigin(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(origin))
        {
            return origin;
        }

        var referer = context.Request.Headers.Referer.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(referer)
            && Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
        {
            return $"{refererUri.Scheme}://{refererUri.Authority}";
        }

        return null;
    }

    private static string NormalizeOrigin(string origin) => origin.Trim().TrimEnd('/');

    private static bool IsSameAuthority(string candidate, string requestAuthority)
    {
        if (string.IsNullOrWhiteSpace(requestAuthority)
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        return string.Equals(
            uri.Authority.Trim(),
            requestAuthority,
            StringComparison.OrdinalIgnoreCase);
    }

    private static async Task RejectAsync(HttpContext context, string detail)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Cross-origin request rejected.",
                Detail = detail
            },
            context.RequestAborted).ConfigureAwait(false);
    }
}