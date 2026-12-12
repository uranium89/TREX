using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Registry;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class SystemRegistryApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Built_in_agents_are_seeded_and_cannot_be_deleted()
    {
        var tenant = NewTenant();
        var client = Client("admin", tenant);

        var agents = await GetAsync<List<AgentDefinitionView>>(client, "/api/system/agents");
        Assert.Equal(5, agents.Count);
        Assert.All(agents, agent => Assert.True(agent.IsBuiltIn));
        Assert.Contains(agents, agent => agent.Key == "mainagent");

        var builtIn = agents[0];
        var deleted = await client.DeleteAsync($"/api/system/agents/{builtIn.Id}");
        Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
    }

    [Fact]
    public async Task Custom_agents_and_skills_are_tenant_scoped()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("admin", tenant);
        var otherClient = Client("admin", other);

        var agent = await PostAsync<AgentDefinitionView>(
            client,
            "/api/system/agents",
            new CreateAgentDefinitionRequest(
                "custom-scout",
                "Custom Scout",
                "Reviews evidence.",
                "Stay within approved scope."));
        Assert.False(agent.IsBuiltIn);

        var updated = await PutAsync<AgentDefinitionView>(
            client,
            $"/api/system/agents/{agent.Id}",
            new CreateAgentDefinitionRequest(
                "custom-scout",
                "Custom Scout",
                "Reviews evidence and notes gaps.",
                "Stay within approved scope."));
        Assert.Contains("notes gaps", updated.Description);

        Assert.Empty(await GetAsync<List<AgentDefinitionView>>(otherClient, "/api/system/agents")
            .ContinueWith(task => task.Result.Where(item => !item.IsBuiltIn).ToList()));

        var deleted = await client.DeleteAsync($"/api/system/agents/{agent.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var skill = await PostAsync<SkillDefinitionView>(
            client,
            "/api/system/skills",
            new CreateSkillDefinitionRequest(
                "Evidence review",
                "Check exact quotes.",
                "1. Read evidence\n2. Verify quote"));
        Assert.True(skill.Enabled);

        var disabled = await PutAsync<SkillDefinitionView>(
            client,
            $"/api/system/skills/{skill.Id}",
            new CreateSkillDefinitionRequest(
                "Evidence review",
                "Check exact quotes.",
                "1. Read evidence",
                false));
        Assert.False(disabled.Enabled);

        var deleteSkill = await client.DeleteAsync($"/api/system/skills/{skill.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteSkill.StatusCode);
    }

    [Fact]
    public async Task Mcp_registration_blocks_private_addresses_and_tools_round_trip()
    {
        var tenant = NewTenant();
        var client = Client("admin", tenant);

        foreach (var endpoint in new[]
        {
            "http://127.0.0.1:8080/rpc",
            "http://localhost:8080/rpc",
            "http://169.254.169.254/latest/meta-data",
            "http://10.0.0.5/rpc"
        })
        {
            var blocked = await client.PostAsJsonAsync(
                "/api/system/mcp",
                new RegisterMcpServerRequest("blocked", endpoint, 1),
                JsonOptions);
            Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        }

        var server = await PostAsync<McpServerView>(
            client,
            "/api/system/mcp",
            new RegisterMcpServerRequest("lab", "https://203.0.113.10/rpc", 1));
        Assert.True(server.IsEnabled);

        var tool = await PostAsync<CustomToolView>(
            client,
            "/api/system/tools/custom",
            new RegisterCustomToolRequest(
                "lab.scan",
                1,
                "Lab scan",
                ActionClass.ActiveRead,
                server.Id,
                "lab_scan",
                "target_host",
                "target_port",
                "{\"type\":\"object\",\"properties\":{}}"));
        Assert.Equal("ActiveRead", tool.ActionClass);

        var disabled = await client.PutAsync(
            $"/api/system/mcp/{server.Id}?enabled=false", null);
        disabled.EnsureSuccessStatusCode();

        var allTools = await GetAsync<SystemToolsView>(client, "/api/system/tools");
        Assert.Contains(allTools.Custom, item => item.Id == tool.Id);

        var deletedTool = await client.DeleteAsync($"/api/system/tools/custom/{tool.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deletedTool.StatusCode);

        var deletedServer = await client.DeleteAsync($"/api/system/mcp/{server.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deletedServer.StatusCode);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PutAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PutAsJsonAsync(path, body, JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";
}