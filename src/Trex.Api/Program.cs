using System.Text.Json.Serialization;

using Trex.Api.Governance;
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Governance;
using Trex.Infrastructure.Graph;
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

app.MapGet("/", () => Results.Ok(new
{
    name = "TREX API",
    status = "governance"
}));

app.MapHealthChecks("/health");
app.MapGovernanceEndpoints();

app.Run();

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program
{
}