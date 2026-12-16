using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Trex.Api.Governance;
using Trex.Api.Identity;
using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Registry;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Tools;

namespace Trex.Api.Registry;

public static class SystemRegistryEndpoints
{
    public static void MapSystemRegistryEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/system").AddEndpointFilter<ActorEndpointFilter>();

        group.MapGet("/agents", ListAgentsAsync);
        group.MapGet("/agents/{id:guid}", GetAgentAsync);
        group.MapPost("/agents", CreateAgentAsync);
        group.MapPut("/agents/{id:guid}", UpdateAgentAsync);
        group.MapDelete("/agents/{id:guid}", DeleteAgentAsync);

        group.MapGet("/skills", ListSkillsAsync);
        group.MapPost("/skills", CreateSkillAsync);
        group.MapPut("/skills/{id:guid}", UpdateSkillAsync);
        group.MapDelete("/skills/{id:guid}", DeleteSkillAsync);

        group.MapGet("/mcp", ListMcpAsync);
        group.MapPost("/mcp", RegisterMcpAsync);
        group.MapPut("/mcp/{id:guid}", SetMcpEnabledAsync);
        group.MapDelete("/mcp/{id:guid}", DeleteMcpAsync);
        group.MapPost("/mcp/{id:guid}/probe", ProbeMcpAsync);

        group.MapGet("/tools", ListToolsAsync);
        group.MapPost("/tools/custom", RegisterToolAsync);
        group.MapPut("/tools/custom/{id:guid}", SetToolEnabledAsync);
        group.MapDelete("/tools/custom/{id:guid}", DeleteToolAsync);
        group.MapPost("/tools/seed-web-defaults", SeedWebDefaultsAsync);
    }

    private static async Task<IResult> ListAgentsAsync(
        HttpContext http, ISystemRegistryStore store, CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await store.ListAgentsAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> GetAgentAsync(
        Guid id, HttpContext http, ISystemRegistryStore store, CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var agent = await store.FindAgentAsync(caller.TenantId, id, cancellationToken);
        return agent is null ? Results.NotFound() : Results.Ok(agent);
    }

    private static async Task<IResult> CreateAgentAsync(
        CreateAgentDefinitionRequest request,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var agent = await store.AddAgentAsync(caller.TenantId, request, false, cancellationToken);
        await AuditAsync(audit, caller, null, "registry.agent.created",
            $"Agent '{agent.Key}' created.", cancellationToken);
        return Results.Created($"/api/system/agents/{agent.Id}", agent);
    }

    private static async Task<IResult> UpdateAgentAsync(
        Guid id,
        CreateAgentDefinitionRequest request,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var agent = await store.UpdateAgentAsync(caller.TenantId, id, request, cancellationToken);
        if (agent is null)
        {
            return Results.NotFound();
        }

        await AuditAsync(audit, caller, null, "registry.agent.updated",
            $"Agent '{agent.Key}' updated.", cancellationToken);
        return Results.Ok(agent);
    }

    private static async Task<IResult> DeleteAgentAsync(
        Guid id,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var existing = await store.FindAgentAsync(caller.TenantId, id, cancellationToken);
        if (existing is null)
        {
            return Results.NotFound();
        }

        if (existing.IsBuiltIn)
        {
            return Results.Problem(
                title: "Built-in agents cannot be deleted.",
                statusCode: StatusCodes.Status409Conflict);
        }

        await store.DeleteAgentAsync(caller.TenantId, id, cancellationToken);
        await AuditAsync(audit, caller, null, "registry.agent.deleted",
            $"Agent '{existing.Key}' deleted.", cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ListSkillsAsync(
        HttpContext http, ISystemRegistryStore store, CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await store.ListSkillsAsync(caller.TenantId, cancellationToken));
    }

    private static async Task<IResult> CreateSkillAsync(
        CreateSkillDefinitionRequest request,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var skill = await store.AddSkillAsync(caller.TenantId, request, cancellationToken);
        await AuditAsync(audit, caller, null, "registry.skill.created",
            $"Skill '{skill.Name}' created.", cancellationToken);
        return Results.Created($"/api/system/skills/{skill.Id}", skill);
    }

    private static async Task<IResult> UpdateSkillAsync(
        Guid id,
        CreateSkillDefinitionRequest request,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var skill = await store.UpdateSkillAsync(caller.TenantId, id, request, cancellationToken);
        if (skill is null)
        {
            return Results.NotFound();
        }

        await AuditAsync(audit, caller, null, "registry.skill.updated",
            $"Skill '{skill.Name}' updated.", cancellationToken);
        return Results.Ok(skill);
    }

    private static async Task<IResult> DeleteSkillAsync(
        Guid id,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        if (!await store.DeleteSkillAsync(caller.TenantId, id, cancellationToken))
        {
            return Results.NotFound();
        }

        await AuditAsync(audit, caller, null, "registry.skill.deleted",
            $"Skill {id:D} deleted.", cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ListMcpAsync(
        HttpContext http,
        ToolRegistryService registry,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var servers = await registry.ListServersAsync(caller.TenantId, cancellationToken);
        return Results.Ok(servers.Select(server => new McpServerView(
            server.Id,
            server.Name,
            server.Endpoint.ToString(),
            server.Version,
            server.IsEnabled,
            server.ApprovedBy,
            server.ApprovedAtUtc)).ToArray());
    }

    private static async Task<IResult> RegisterMcpAsync(
        RegisterMcpServerRequest request,
        HttpContext http,
        ToolRegistryService registry,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        if (!await IsSafeOutboundEndpointAsync(request.Endpoint, cancellationToken))
        {
            return Results.Problem(
                title: "MCP endpoint resolves to a loopback, private, link-local, or metadata address.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var caller = ApiCaller.From(http);
        var server = await registry.RegisterServerAsync(
            caller.TenantId,
            request.Name,
            request.Endpoint,
            request.Version,
            request.Enabled,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Created(
            $"/api/system/mcp/{server.Id}",
            new McpServerView(
                server.Id, server.Name, server.Endpoint.ToString(), server.Version,
                server.IsEnabled, server.ApprovedBy, server.ApprovedAtUtc));
    }

    private static async Task<IResult> SetMcpEnabledAsync(
        Guid id,
        bool enabled,
        HttpContext http,
        IToolRegistryRepository repository,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var server = await repository.FindServerAsync(caller.TenantId, id, cancellationToken);
        if (server is null)
        {
            return Results.NotFound();
        }

        server.SetEnabled(enabled);
        await repository.SaveServerAsync(server, cancellationToken);
        await AuditAsync(audit, caller, null, "registry.mcp.updated",
            $"MCP server '{server.Name}' set enabled={enabled}.", cancellationToken);
        return Results.Ok(new McpServerView(
            server.Id, server.Name, server.Endpoint.ToString(), server.Version,
            server.IsEnabled, server.ApprovedBy, server.ApprovedAtUtc));
    }

    private static async Task<IResult> DeleteMcpAsync(
        Guid id,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        if (!await store.DeleteMcpServerAsync(caller.TenantId, id, cancellationToken))
        {
            return Results.NotFound();
        }

        await AuditAsync(audit, caller, null, "registry.mcp.deleted",
            $"MCP server {id:D} deleted.", cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ProbeMcpAsync(
        Guid id,
        HttpContext http,
        IToolRegistryRepository repository,
        IMcpClient client,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var server = await repository.FindServerAsync(caller.TenantId, id, cancellationToken);
        if (server is null)
        {
            return Results.NotFound();
        }

        if (!await IsSafeOutboundEndpointAsync(server.Endpoint.ToString(), cancellationToken))
        {
            return Results.Problem(
                title: "MCP endpoint resolves to a blocked address.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var tools = await client.ListToolsAsync(server, cancellationToken);
        return Results.Ok(tools.Select(tool => new { tool.Name, tool.Description }).ToArray());
    }

    private static async Task<IResult> ListToolsAsync(
        HttpContext http,
        ToolRegistryService registry,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var tools = await registry.ListToolsAsync(caller.TenantId, cancellationToken);
        var catalogPath = configuration["Tools:CatalogPath"]
            ?? Path.Combine(AppContext.BaseDirectory, "deploy", "tools", "catalog.json");
        var builtIn = new List<BuiltInToolView>();
        if (File.Exists(catalogPath))
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(catalogPath, cancellationToken));
            if (document.RootElement.TryGetProperty("images", out var images)
                && images.ValueKind == JsonValueKind.Array)
            {
                foreach (var image in images.EnumerateArray())
                {
                    builtIn.Add(new BuiltInToolView(
                        image.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                        image.TryGetProperty("reference", out var reference) ? reference.GetString() ?? "" : "",
                        image.TryGetProperty("purpose", out var purpose) ? purpose.GetString() ?? "" : ""));
                }
            }
        }

        return Results.Ok(new SystemToolsView(
            builtIn,
            tools.Select(tool => new CustomToolView(
                tool.Id, tool.Name, tool.Version, tool.Description, tool.ActionClass.ToString(),
                tool.McpServerId, tool.RemoteName, tool.IsEnabled, tool.ApprovedBy,
                tool.CreatedAtUtc)).ToArray()));
    }

    private static async Task<IResult> RegisterToolAsync(
        RegisterCustomToolRequest request,
        HttpContext http,
        ToolRegistryService registry,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        JsonElement schema;
        try
        {
            schema = JsonDocument.Parse(request.ParametersSchemaJson).RootElement.Clone();
        }
        catch (JsonException)
        {
            return Results.Problem(
                title: "Parameters schema must be valid JSON.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var caller = ApiCaller.From(http);
        var tool = await registry.RegisterToolAsync(
            caller.TenantId,
            request.Name,
            request.Version,
            request.Description,
            request.ActionClass,
            schema,
            request.McpServerId,
            request.RemoteName,
            request.TargetHostArgument,
            request.TargetPortArgument,
            request.Enabled,
            caller.Actor,
            Guid.NewGuid().ToString("N"),
            cancellationToken);
        return Results.Created(
            $"/api/system/tools/custom/{tool.Id}",
            new CustomToolView(
                tool.Id, tool.Name, tool.Version, tool.Description, tool.ActionClass.ToString(),
                tool.McpServerId, tool.RemoteName, tool.IsEnabled, tool.ApprovedBy,
                tool.CreatedAtUtc));
    }

    private static async Task<IResult> SetToolEnabledAsync(
        Guid id,
        bool enabled,
        HttpContext http,
        IToolRegistryRepository repository,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var tool = await repository.FindToolAsync(caller.TenantId, id, cancellationToken);
        if (tool is null)
        {
            return Results.NotFound();
        }

        tool.SetEnabled(enabled);
        await repository.SaveToolAsync(tool, cancellationToken);
        await AuditAsync(audit, caller, null, "registry.tool.updated",
            $"Tool '{tool.Name}' set enabled={enabled}.", cancellationToken);
        return Results.Ok(new CustomToolView(
            tool.Id, tool.Name, tool.Version, tool.Description, tool.ActionClass.ToString(),
            tool.McpServerId, tool.RemoteName, tool.IsEnabled, tool.ApprovedBy,
            tool.CreatedAtUtc));
    }

    private static async Task<IResult> DeleteToolAsync(
        Guid id,
        HttpContext http,
        ISystemRegistryStore store,
        AuditService audit,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        if (!await store.DeleteCustomToolAsync(caller.TenantId, id, cancellationToken))
        {
            return Results.NotFound();
        }

        await AuditAsync(audit, caller, null, "registry.tool.deleted",
            $"Custom tool {id:D} deleted.", cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> SeedWebDefaultsAsync(
        HttpContext http,
        WebToolSeederService seeder,
        CancellationToken cancellationToken)
    {
        if (DenyMutations(http) is { } denied)
        {
            return denied;
        }

        var caller = ApiCaller.From(http);
        var result = await seeder
            .SeedAsync(caller.TenantId, caller.Actor, Guid.NewGuid().ToString("N"), cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new WebToolSeedView(
            result.ServerCreated,
            result.Tools
                .Select(tool => new SeededWebTool(
                    tool.Id,
                    tool.Name,
                    tool.Version,
                    tool.ActionClass.ToString(),
                    tool.IsEnabled))
                .ToArray()));
    }

    private static IResult? DenyMutations(HttpContext http)
    {
        if (http.Items[IdentityEndpoints.UserItemKey] is not AuthenticatedUser user)
        {
            return null;
        }

        return user.Has(Capability.ManageIntegrations)
            ? null
            : Results.Problem(
                title: "Registry mutations require ManageIntegrations.",
                statusCode: StatusCodes.Status403Forbidden);
    }

    private static Task<Trex.Domain.Audit.AuditEntry> AuditAsync(
        AuditService audit,
        ApiCaller caller,
        Guid? engagementId,
        string action,
        string reason,
        CancellationToken cancellationToken) =>
        audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = caller.TenantId,
                EngagementId = engagementId?.ToString("D"),
                ActorId = caller.Actor.Id,
                ActorCategory = caller.Actor.Category,
                Action = action,
                OccurredAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = AuditOutcome.Allowed,
                Reason = reason
            },
            cancellationToken);

    private static async Task<bool> IsSafeOutboundEndpointAsync(
        string endpoint,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.Host, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await Dns.GetHostAddressesAsync(uri.Host, cancellationToken);
            }
            catch (SocketException)
            {
                return false;
            }
        }

        return addresses.Length > 0 && addresses.All(IsPublic);
    }

    private static bool IsPublic(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254)
                || bytes[0] == 127
                || bytes[0] == 0);
        }

        return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
            || address.Equals(IPAddress.IPv6Loopback));
    }
}
internal sealed record SeededWebTool(
    Guid Id,
    string Name,
    int Version,
    string ActionClass,
    bool Enabled);

internal sealed record WebToolSeedView(bool ServerCreated, IReadOnlyList<SeededWebTool> Tools);