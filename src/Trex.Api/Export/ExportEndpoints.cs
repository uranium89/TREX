using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Application.Export;
using Trex.Application.Identity;

using Trex.Domain.Identity;
namespace Trex.Api.Export;

public static class ExportEndpoints
{
    public static void MapExportEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(
            "/openapi/v1.json",
            (HttpContext context, IConfiguration configuration) =>
                ResolveUser(context, configuration) is null
                    ? Results.Problem(
                        title: "Authentication is required.",
                        statusCode: StatusCodes.Status401Unauthorized)
                    : Results.Text(ExportOpenApi.Json, "application/json"));

        app.MapGet(
            "/api/export/findings/{engagementId:guid}",
            async (
                Guid engagementId,
                string? format,
                HttpContext context,
                IConfiguration configuration,
                FindingExportService service,
                CancellationToken cancellationToken) =>
            {
                var user = ResolveUser(context, configuration);
                if (user is null)
                {
                    return Results.Problem(
                        title: "Authentication is required.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                var document = string.Equals(format, "sarif", StringComparison.OrdinalIgnoreCase)
                    ? await service.ExportSarifAsync(user, user.TenantId, engagementId, cancellationToken)
                    : await service.ExportJsonAsync(user, user.TenantId, engagementId, cancellationToken);
                return Results.File(document.Content, document.ContentType, document.FileName);
            });
    }

    private static AuthenticatedUser? ResolveUser(HttpContext context, IConfiguration configuration)
    {
        var user = context.Items[IdentityEndpoints.UserItemKey] as AuthenticatedUser;
        if (user is null
            && configuration.GetValue("Auth:AllowHeaderFallback", defaultValue: false)
            && ApiCaller.TryRead(context) is { } caller)
        {
            user = AuthenticatedUser.Create(
                caller.Actor.Id,
                caller.TenantId,
                [TrexRole.EngagementLead]);
        }

        return user;
    }
}