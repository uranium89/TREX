using System.Text.Json.Serialization;

using Trex.Api.Export;
using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Findings;
using Trex.Infrastructure.Governance;
using Trex.Infrastructure.Graph;
using Trex.Infrastructure.Identity;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Observability;
using Trex.Infrastructure.Persistence;
using Trex.Infrastructure.Scope;
using Trex.Infrastructure.Tools;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTrexObservability(builder.Configuration);
builder.Services.AddTrexPersistence(builder.Configuration);
builder.Services.AddTrexAudit();
builder.Services.AddTrexEngagements();
builder.Services.AddTrexGovernance();
builder.Services.AddTrexScope();
builder.Services.AddTrexLlm(builder.Configuration);
builder.Services.AddTrexBudgets();
builder.Services.AddTrexGraph();
builder.Services.AddTrexTools();
builder.Services.AddScoped<Trex.Application.Findings.IFindingRepository,
    Trex.Infrastructure.Findings.EfFindingRepository>();
builder.Services.AddScoped<Trex.Application.Export.FindingExportService>();
builder.Services.AddTrexIdentity();
var oidcAuthority = builder.Configuration["Oidc:Authority"];
if (string.IsNullOrWhiteSpace(oidcAuthority))
{
    builder.Services.AddSingleton<Trex.Application.Identity.IOidcTokenValidator,
        UnavailableOidcTokenValidator>();
}
else
{
    builder.Services.AddSingleton<Trex.Application.Identity.IOidcTokenValidator>(
        new Trex.Application.Identity.OidcTokenValidator(new Trex.Application.Identity.OidcOptions
        {
            Authority = oidcAuthority,
            Audience = builder.Configuration["Oidc:Audience"] ?? "trex-api",
            Issuer = builder.Configuration["Oidc:Issuer"],
            RequireHttpsMetadata = builder.Configuration.GetValue("Oidc:RequireHttpsMetadata", true)
        }));
}
builder.Services.AddTrexAgentRuntime();
builder.Services.AddTrexTraces();
builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GovernanceExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

await app.Services.MigrateTrexDatabaseAsync();

app.UseExceptionHandler();
app.UseMiddleware<IdentitySessionMiddleware>();
app.Use(async (context, next) =>
{
    var tenant = context.RequestServices.GetRequiredService<Trex.Application.Identity.ITenantContext>();
    if (context.Items[IdentityEndpoints.UserItemKey] is Trex.Application.Identity.AuthenticatedUser user)
    {
        tenant.SetTenant(user.TenantId);
    }
    else if (Trex.Api.Governance.ApiCaller.TryRead(context) is { } caller)
    {
        tenant.SetTenant(caller.TenantId);
    }

    try
    {
        await next(context);
    }
    finally
    {
        tenant.Clear();
    }
});

app.MapGet("/", () => Results.Ok(new
{
    name = "TREX API",
    status = "governance"
}));

app.MapHealthChecks("/health");
app.MapGovernanceEndpoints();
app.MapIdentityEndpoints();
app.MapExportEndpoints();

app.Run();

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program
{
}