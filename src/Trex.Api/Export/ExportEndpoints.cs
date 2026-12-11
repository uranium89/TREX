using Trex.Api.Identity;
using Trex.Application.Export;
using Trex.Application.Identity;

namespace Trex.Api.Export;

public static class ExportEndpoints
{
    public static void MapExportEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(
                "/openapi/v1.json",
                () => Results.Text(ExportOpenApi.Json, "application/json"))
            .AllowAnonymous();

        app.MapGet(
                "/api/export/findings/{engagementId:guid}",
                async (
                    Guid engagementId,
                    string? format,
                    HttpContext context,
                    FindingExportService service,
                    CancellationToken cancellationToken) =>
                {
                    if (context.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
                    {
                        return Results.Problem(
                            title: "Authentication is required.",
                            statusCode: StatusCodes.Status401Unauthorized);
                    }

                    var document = string.Equals(format, "sarif", StringComparison.OrdinalIgnoreCase)
                        ? await service.ExportSarifAsync(user, user.TenantId, engagementId, cancellationToken)
                        : await service.ExportJsonAsync(user, user.TenantId, engagementId, cancellationToken);
                    return Results.File(document.Content, document.ContentType, document.FileName);
                })
            .AddEndpointFilter(new CapabilityEndpointFilter(Capability.ExportEvidence));
    }
}