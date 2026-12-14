using System.Text.Json;

using Trex.Application.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Tools;

namespace Trex.Application.Tools;

/// <summary>Outcome of idempotently seeding the default web assessment tools.</summary>
public sealed record WebToolSeedResult(
    IReadOnlyList<ToolDefinition> Tools,
    bool ServerCreated);

/// <summary>
/// Registers the clean-room web scanner tools and allowlists them for an engagement. It is
/// human-invoked only: tool registration never comes from model output, and an allowlist
/// entry always references the exact approved tool version.
/// </summary>
public sealed class WebToolSeederService
{
    public const string ServerName = "trex-web-scanner";
    public const string ServerEndpoint = "https://trex-web-scanner.invalid";
    public const string HttpInspect = "web.http_inspect";
    public const string CrawlLinks = "web.crawl_links";
    public const string PassiveChecks = "web.passive_checks";
    public const int ToolVersion = 1;

    private static readonly string[] PassiveTools = [HttpInspect, PassiveChecks];
    private static readonly string[] ActiveReadTools = [CrawlLinks];

    private readonly IToolRegistryRepository _repository;
    private readonly ToolRegistryService _registry;

    public WebToolSeederService(
        IToolRegistryRepository repository,
        ToolRegistryService registry)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public async Task<WebToolSeedResult> SeedAsync(
        string tenantId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentNullException.ThrowIfNull(actor);

        var server = await _repository
            .FindLatestServerAsync(tenantId, ServerName, cancellationToken)
            .ConfigureAwait(false);
        var serverCreated = false;
        if (server is null)
        {
            server = await _registry
                .RegisterServerAsync(
                    tenantId,
                    ServerName,
                    ServerEndpoint,
                    version: 1,
                    enabled: true,
                    actor,
                    correlationId,
                    cancellationToken)
                .ConfigureAwait(false);
            serverCreated = true;
        }

        if (!server.IsEnabled)
        {
            throw new ToolRegistrationAuthorizationException(
                "The web scanner server is disabled; enable it before seeding tools.");
        }

        var tools = new List<ToolDefinition>();
        foreach (var name in PassiveTools.Concat(ActiveReadTools))
        {
            var existing = await _repository
                .FindLatestToolAsync(tenantId, name, cancellationToken)
                .ConfigureAwait(false);
            tools.Add(existing ?? await RegisterAsync(server.Id, name, cancellationToken)
                .ConfigureAwait(false));
        }

        return new WebToolSeedResult(tools, serverCreated);

        async Task<ToolDefinition> RegisterAsync(
            Guid serverId,
            string name,
            CancellationToken token)
        {
            var (actionClass, schema) = name switch
            {
                HttpInspect => (ActionClass.Passive, HttpInspectSchema()),
                PassiveChecks => (ActionClass.Passive, PassiveChecksSchema()),
                _ => (ActionClass.ActiveRead, CrawlLinksSchema())
            };

            return await _registry
                .RegisterToolAsync(
                    tenantId,
                    name,
                    ToolVersion,
                    Describe(name),
                    actionClass,
                    schema,
                    serverId,
                    remoteName: name,
                    targetHostArgument: "host",
                    targetPortArgument: "port",
                    enabled: true,
                    actor,
                    correlationId,
                    token)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Allowlists the seeded web tools that the RoE's permitted action classes cover. It is a
    /// no-op when a tool has not been seeded in this tenant.
    /// </summary>
    public async Task<IReadOnlyList<string>> AllowDefaultsForEngagementAsync(
        string tenantId,
        Guid engagementId,
        RulesOfEngagement roe,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentNullException.ThrowIfNull(roe);
        ArgumentNullException.ThrowIfNull(actor);

        var names = new List<string>();
        if (roe.PermittedActionClasses.Contains(ActionClass.Passive))
        {
            names.AddRange(PassiveTools);
        }

        if (roe.PermittedActionClasses.Contains(ActionClass.ActiveRead))
        {
            names.AddRange(ActiveReadTools);
        }

        var allowed = new List<string>();
        foreach (var name in names)
        {
            var tool = await _repository
                .FindLatestToolAsync(tenantId, name, cancellationToken)
                .ConfigureAwait(false);
            if (tool is null || !tool.IsEnabled)
            {
                continue;
            }

            await _registry
                .AllowToolAsync(
                    tenantId,
                    engagementId,
                    tool.Id,
                    tool.Version,
                    enabled: true,
                    actor,
                    correlationId,
                    cancellationToken)
                .ConfigureAwait(false);
            allowed.Add(name);
        }

        return allowed;
    }

    private static string Describe(string name) => name switch
    {
        HttpInspect => "Bounded, non-destructive HTTP(S) header, TLS, and cookie inspection.",
        PassiveChecks => "Passive analysis of already captured HTTP responses; issues no requests.",
        _ => "Bounded same-origin GET-only link discovery."
    };

    private static JsonElement HttpInspectSchema() => ParseSchema(
        """
        {
          "type": "object",
          "properties": {
            "host": { "type": "string", "minLength": 1, "maxLength": 253 },
            "port": { "type": "integer", "minimum": 1, "maximum": 65535 },
            "scheme": { "type": "string", "enum": ["http", "https"] },
            "path": { "type": "string", "minLength": 1, "maxLength": 1024 }
          },
          "required": ["host", "port"],
          "additionalProperties": false
        }
        """);

    private static JsonElement CrawlLinksSchema() => ParseSchema(
        """
        {
          "type": "object",
          "properties": {
            "host": { "type": "string", "minLength": 1, "maxLength": 253 },
            "port": { "type": "integer", "minimum": 1, "maximum": 65535 },
            "scheme": { "type": "string", "enum": ["http", "https"] },
            "path": { "type": "string", "minLength": 1, "maxLength": 1024 },
            "maxPages": { "type": "integer", "minimum": 1, "maximum": 25 },
            "maxDepth": { "type": "integer", "minimum": 0, "maximum": 2 }
          },
          "required": ["host", "port"],
          "additionalProperties": false
        }
        """);

    private static JsonElement PassiveChecksSchema() => ParseSchema(
        """
        {
          "type": "object",
          "properties": {
            "host": { "type": "string", "minLength": 1, "maxLength": 253 },
            "port": { "type": "integer", "minimum": 1, "maximum": 65535 },
            "responses": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "url": { "type": "string", "maxLength": 2048 },
                  "statusLine": { "type": "string", "maxLength": 200 },
                  "headers": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "properties": {
                        "name": { "type": "string", "minLength": 1, "maxLength": 100 },
                        "value": { "type": "string", "maxLength": 2000 }
                      },
                      "required": ["name"],
                      "additionalProperties": false
                    }
                  },
                  "body": { "type": "string", "maxLength": 16000 }
                },
                "additionalProperties": false
              }
            }
          },
          "required": ["host", "port"],
          "additionalProperties": false
        }
        """);

    private static JsonElement ParseSchema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}