using System.Globalization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Application.Mcp;

namespace Trex.Api.Mcp;

/// <summary>
/// Authenticates MCP requests from a Bearer API key and populates the server-side caller
/// context. All auth failures return the same JSON-RPC <c>-32001</c> so callers cannot
/// enumerate keys or infer why a credential was rejected.
/// </summary>
internal sealed class McpBearerAuthFilter(
    ApiKeyService apiKeys,
    McpRequestLimiter limiter) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = ExtractBearer(http.Request.Headers.Authorization.ToString());
        if (key is null)
        {
            return McpErrorResponses.JsonRpcError(null, -32001, "Not authenticated.");
        }

        if (!limiter.TryAcquireForClient(
                http.Connection.RemoteIpAddress?.ToString(),
                out var retryAfter))
        {
            http.Response.Headers.RetryAfter =
                Math.Ceiling(Math.Max(1, retryAfter.TotalSeconds)).ToString("0", CultureInfo.InvariantCulture);
            return McpErrorResponses.JsonRpcError(null, -32029, "Rate limited.");
        }

        var result = await apiKeys.ValidateAsync(key, http.RequestAborted).ConfigureAwait(false);
        if (result is null)
        {
            return McpErrorResponses.JsonRpcError(null, -32001, "Not authenticated.");
        }

        if (!limiter.TryAcquireForKey(SessionService.Hash(key), out retryAfter))
        {
            http.Response.Headers.RetryAfter =
                Math.Ceiling(Math.Max(1, retryAfter.TotalSeconds)).ToString("0", CultureInfo.InvariantCulture);
            return McpErrorResponses.JsonRpcError(null, -32029, "Rate limited.");
        }

        // The validated key is the only source of tenant identity for MCP requests; headers
        // such as X-Tenant-Id are never consulted.
        http.RequestServices
            .GetRequiredService<Trex.Application.Identity.ITenantContext>()
            .SetTenant(result.TenantId);

        var caller = McpRequestContext.ForServiceAccount(
            result.TenantId,
            result.Id,
            result.Capabilities,
            Guid.NewGuid().ToString("N"));
        http.Items[McpEndpoints.CallerItemKey] = caller;
        return await next(context).ConfigureAwait(false);
    }

    private static string? ExtractBearer(string? authorization)
    {
        if (string.IsNullOrWhiteSpace(authorization)
            || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var key = authorization["Bearer ".Length..].Trim();
        return string.IsNullOrEmpty(key) || key.Length > 256 ? null : key;
    }
}