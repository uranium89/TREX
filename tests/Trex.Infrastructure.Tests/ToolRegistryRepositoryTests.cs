using Microsoft.EntityFrameworkCore;

using Trex.Domain.Governance;
using Trex.Domain.Tools;
using Trex.Infrastructure.Tools;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class ToolRegistryRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly string[] Required = ["host", "port"];

    [Fact]
    public async Task Servers_tools_and_allowlists_round_trip()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfToolRegistryRepository(context);
        var server = McpServerDefinition.Create(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, true, "human-1", Now);
        await repository.AddServerAsync(server);
        var tool = ToolDefinition.Create(
            "tenant-a", "http.get", 1, "Read a URL.", ActionClass.Passive,
            Schema(), server.Id, "http_get", "host", "port", true, "human-1", Now);
        await repository.AddToolAsync(tool);
        var allowlist = EngagementToolAllowlist.Create(
            "tenant-a", Guid.NewGuid(), tool.Id, 1, true, "human-1", Now);
        await repository.UpsertAllowlistAsync(allowlist);

        var storedServer = await repository.FindServerAsync("tenant-a", server.Id);
        var storedTool = await repository.FindLatestToolAsync("tenant-a", "http.get");
        var storedAllowlist = await repository.FindAllowlistAsync(
            "tenant-a", allowlist.EngagementId, tool.Id);

        Assert.NotNull(storedServer);
        Assert.Equal("http_get", storedTool!.RemoteName);
        Assert.Equal(ActionClass.Passive, storedTool.ActionClass);
        Assert.True(storedAllowlist!.IsEnabled);
        Assert.Empty(await repository.ListToolsAsync("tenant-b"));
    }

    [Fact]
    public async Task Duplicate_tool_name_and_version_is_rejected()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfToolRegistryRepository(context);
        var server = McpServerDefinition.Create(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, true, "human-1", Now);
        await repository.AddServerAsync(server);
        var tool = ToolDefinition.Create(
            "tenant-a", "http.get", 1, "Read", ActionClass.Passive,
            Schema(), server.Id, "http_get", "host", "port", true, "human-1", Now);
        await repository.AddToolAsync(tool);

        var duplicate = ToolDefinition.Create(
            "tenant-a", "http.get", 1, "Read again", ActionClass.Passive,
            Schema(), server.Id, "http_get_2", "host", "port", true, "human-2", Now);

        await Assert.ThrowsAsync<DbUpdateException>(() => repository.AddToolAsync(duplicate));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static System.Text.Json.JsonElement Schema() =>
        System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                host = new { type = "string" },
                port = new { type = "integer" }
            },
            required = Required,
            additionalProperties = false
        });
}