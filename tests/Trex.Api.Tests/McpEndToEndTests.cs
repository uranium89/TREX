using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class McpEndToEndTests(ApiFactory factory)
{
    private static readonly ActorContext Operator = new("operator-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);
    private static readonly string[] Required = ["host", "port"];

    [Fact]
    public async Task Agent_initializes_lists_reads_and_runs_a_governed_tool_over_mcp()
    {
        var tenant = $"tenant-mcp-{Guid.NewGuid():N}";
        var engagementId = await SeedRunningEngagementAsync(tenant);

        var key = await CreateKeyAsync(tenant);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);

        var initialize = await PostRpcAsync(
            client, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        using (var init = JsonDocument.Parse(initialize))
        {
            Assert.Equal(
                "2024-11-05",
                init.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
        }

        var toolsList = await PostRpcAsync(
            client, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var toolNames = new List<string>();
        using (var list = JsonDocument.Parse(toolsList))
        {
            foreach (var tool in list.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray())
            {
                toolNames.Add(tool.GetProperty("name").GetString() ?? string.Empty);
            }
        }

        Assert.Contains("trex.list_engagements", toolNames);
        Assert.Contains("trex.run_tool", toolNames);
        Assert.Contains("trex.transition_engagement", toolNames);

        var read = await CallToolAsync(client, "trex.list_engagements", new { });
        Assert.False(read.IsError);
        Assert.Contains(engagementId.ToString("D"), read.Text);

        var denied = await CallToolAsync(
            client, "trex.run_tool",
            new
            {
                engagementId = engagementId.ToString("D"),
                toolName = "nope.tool",
                arguments = """{"host":"localhost","port":443}"""
            });
        Assert.True(denied.IsError);
        Assert.Contains("Denied: Tool is not registered or is disabled.", denied.Text);

        var run = await CallToolAsync(
            client, "trex.run_tool",
            new
            {
                engagementId = engagementId.ToString("D"),
                toolName = "http.get",
                arguments = """{"host":"localhost","port":443}"""
            });
        // The governed path is proven by reaching the (test-unconfigured) sandbox: scope, allowlist,
        // approved RoE, and policy all passed, and only the sandbox adapter failed closed.
        Assert.True(run.IsError);
        Assert.Contains("Tool execution or evidence capture failed", run.Text);
    }

    private async Task<Guid> SeedRunningEngagementAsync(string tenant)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var clock = services.GetRequiredService<IClock>();
        var audit = services.GetRequiredService<AuditService>();
        var engagements = services.GetRequiredService<IEngagementRepository>();
        var roes = services.GetRequiredService<IRoeRepository>();
        var policies = services.GetRequiredService<IActionPolicyRepository>();
        var tools = services.GetRequiredService<IToolRegistryRepository>();

        var engagementService = new EngagementService(engagements, audit, clock);
        var roeService = new RoeService(roes, engagements, audit, clock);
        var policyService = new ActionPolicyService(policies, audit, clock);
        var toolService = new ToolRegistryService(tools, audit, clock);

        var engagement = await engagementService.CreateAsync(tenant, "MCP E2E", Operator, "create");
        await engagementService.TransitionAsync(
            tenant, engagement.Id, EngagementTransitionKind.SubmitForApproval, Operator, "submit");
        await engagementService.TransitionAsync(
            tenant, engagement.Id, EngagementTransitionKind.Approve, Operator, "approve");

        var roe = await roeService.CreateDraftAsync(
            tenant,
            engagement.Id,
            new RoeContent
            {
                AuthorizingParty = "Example Customer Security",
                DocumentHash = new string('a', 64),
                SignatureMetadata = "signature-id=mcp-e2e",
                ValidFromUtc = clock.UtcNow.AddHours(-1),
                ValidUntilUtc = clock.UtcNow.AddHours(2),
                TimeZoneId = "UTC",
                AllowRules = [ScopeRule.Create(ScopeListKind.Allow, "localhost")],
                DenyRules = [],
                PermittedActionClasses = [ActionClass.Passive],
                RateLimits = [RateLimit.Create("actions", 2, TimeSpan.FromMinutes(1))]
            },
            Operator,
            "roe-create");
        await roeService.ApproveAsync(tenant, engagement.Id, roe.Version, Reviewer, "roe-approve");

        await policyService.ConfigureAsync(
            tenant,
            engagement.Id,
            new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveRead] = ApprovalMode.Forbid,
                [ActionClass.ActiveIntrusive] = ApprovalMode.Forbid,
                [ActionClass.Destructive] = ApprovalMode.Forbid
            },
            Operator,
            "policy");

        var server = await toolService.RegisterServerAsync(
            tenant, "e2e-mcp", "https://203.0.113.10/rpc", 1, true, Operator, "server");
        var tool = await toolService.RegisterToolAsync(
            tenant,
            "http.get",
            1,
            "Read a URL.",
            ActionClass.Passive,
            JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new
                {
                    host = new { type = "string" },
                    port = new { type = "integer", minimum = 1, maximum = 65535 }
                },
                required = Required,
                additionalProperties = false
            }),
            server.Id,
            "http_get",
            "host",
            "port",
            true,
            Operator,
            "tool");
        await toolService.AllowToolAsync(
            tenant, engagement.Id, tool.Id, tool.Version, true, Operator, "allow");

        var authorization = await roeService.GetAuthorizationAsync(tenant, engagement.Id, clock.UtcNow);
        Assert.NotNull(authorization);
        await engagementService.TransitionAsync(
            tenant,
            engagement.Id,
            EngagementTransitionKind.Start,
            Operator,
            "start",
            authorization: authorization);

        return engagement.Id;
    }

    private async Task<string> CreateKeyAsync(string tenant)
    {
        using var scope = factory.Services.CreateScope();
        var created = await scope.ServiceProvider.GetRequiredService<ApiKeyService>().CreateAsync(
            tenant,
            "mcp-e2e-agent",
            new HashSet<Capability>
            {
                Capability.ReadEvidence,
                Capability.RunEngagement,
                Capability.ViewAudit
            },
            null,
            new ActorContext("admin", AuditActorCategory.Human),
            Guid.NewGuid().ToString("N"));
        return created.PlaintextKey;
    }

    private static async Task<string> PostRpcAsync(HttpClient client, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<CallOutcome> CallToolAsync(
        HttpClient client,
        string name,
        object arguments)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "tools/call",
                @params = new { name, arguments }
            })
        };
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var result = document.RootElement.GetProperty("result");
        var isError = result.TryGetProperty("isError", out var isErrorElement)
            && isErrorElement.GetBoolean();
        var content = result.GetProperty("content");
        var text = content.GetArrayLength() > 0
            ? content[0].GetProperty("text").GetString() ?? string.Empty
            : string.Empty;
        return new CallOutcome(isError, text);
    }

    private sealed record CallOutcome(bool IsError, string Text);
}