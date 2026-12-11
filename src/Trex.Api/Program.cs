using Trex.Infrastructure.Observability;
using Trex.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTrexObservability(builder.Configuration);
builder.Services.AddTrexPersistence(builder.Configuration);
builder.Services.AddHealthChecks();

var app = builder.Build();

await app.Services.MigrateTrexDatabaseAsync();

app.MapGet("/", () => Results.Ok(new
{
    name = "TREX API",
    status = "foundation"
}));

app.MapHealthChecks("/health");

app.Run();

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program
{
}