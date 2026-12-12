namespace Trex.Web.Services;

/// <summary>
/// Holds the operator session cookie for the lifetime of one Blazor circuit. The cookie is
/// captured from the initial HTTP request and forwarded only by server-side typed clients; it
/// is never exposed to browser JavaScript or persisted in URL state.
/// </summary>
public sealed class WebSessionCookieStore
{
    public string? CookieHeader { get; set; }
}
