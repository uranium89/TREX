namespace Trex.Web.Services;

/// <summary>
/// Forwards the browser's session cookie to the TREX API from server-side calls. The circuit
/// keeps a scoped copy because <see cref="IHttpContextAccessor"/> is only populated during the
/// initial request; later interactive events still need the same authenticated session.
/// </summary>
public sealed class ApiCookieForwardingHandler(
    IHttpContextAccessor accessor,
    WebSessionCookieStore store) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var cookie = accessor.HttpContext?.Request.Headers.Cookie.ToString();
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            store.CookieHeader = cookie;
        }
        else
        {
            cookie = store.CookieHeader;
        }

        if (!string.IsNullOrWhiteSpace(cookie) && !request.Headers.Contains("Cookie"))
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
