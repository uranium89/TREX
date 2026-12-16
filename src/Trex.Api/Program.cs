using System.Text.Json.Serialization;

using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;

using Trex.Api.Chat;
using Trex.Api.Evidence;
using Trex.Api.Export;
using Trex.Api.Governance;
using Trex.Api.Graph;
using Trex.Api.Identity;
using Trex.Api.Llm;
using Trex.Api.Mcp;
using Trex.Api.Ops;
using Trex.Api.Registry;
using Trex.Api.Security;
using Trex.Application.Sandbox;
using Trex.Application.Security;
using Trex.Application.Tools;
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Archive;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Evidence;
using Trex.Infrastructure.Findings;
using Trex.Infrastructure.Governance;
using Trex.Infrastructure.Graph;
using Trex.Infrastructure.Identity;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Mcp;
using Trex.Infrastructure.Observability;
using Trex.Infrastructure.Persistence;
using Trex.Infrastructure.Reporting;
using Trex.Infrastructure.Retention;
using Trex.Infrastructure.Sandbox;
using Trex.Infrastructure.Scope;
using Trex.Infrastructure.Security;
using Trex.Infrastructure.Tools;
using Trex.Infrastructure.Workspace;

var builder = WebApplication.CreateBuilder(args);
var logBuffer = new Trex.Infrastructure.Observability.LogRingBuffer();
builder.Services.AddSingleton(logBuffer);
builder.Logging.AddProvider(new Trex.Infrastructure.Observability.RingBufferLoggerProvider(logBuffer));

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
builder.Services.AddTrexMcp();

// Sandbox composition is explicit and fail-closed: Disabled keeps the unconfigured sandbox.
var sandboxMode = builder.Configuration.GetValue("Sandbox:Mode", SandboxMode.Disabled);
var sandboxProxyBindAddress = builder.Configuration["Sandbox:ProxyBindAddress"] ?? "127.0.0.1";
var sandboxContainerProxyHost =
    builder.Configuration["Sandbox:ContainerProxyHost"] ?? "host.docker.internal";
builder.Services.AddSingleton(new SandboxExecutionOptions
{
    Mode = sandboxMode,
    CatalogPath = builder.Configuration["Sandbox:CatalogPath"] ?? "deploy/tools/catalog.json",
    ProxyBindAddress = sandboxProxyBindAddress,
    ContainerProxyHost = sandboxContainerProxyHost
});
if (sandboxMode == SandboxMode.Docker)
{
    builder.Services.AddTrexSandbox(
        new DockerSandboxOptions { HostGatewayAlias = sandboxContainerProxyHost });
    builder.Services.AddTrexEgressAuthorization();
    builder.Services.AddScoped<EgressProxyLeaseManager>();
    builder.Services.AddScoped<IToolExecutionSandbox, SandboxedToolExecutionAdapter>();
}
else if (sandboxMode == SandboxMode.Mcp)
{
    builder.Services.AddTrexLocalLabTools();
}
builder.Services.AddScoped<Trex.Application.Findings.IFindingRepository,
    Trex.Infrastructure.Findings.EfFindingRepository>();
builder.Services.AddScoped<Trex.Application.Export.FindingExportService>();
builder.Services.TryAddScoped<Trex.Application.Evidence.IEvidenceReader,
    Trex.Infrastructure.Findings.UnavailableEvidenceReader>();
builder.Services.AddScoped<Trex.Application.Findings.IFindingCatalog,
    Trex.Infrastructure.Findings.EfFindingCatalog>();
builder.Services.AddScoped<Trex.Application.Evidence.ITrafficFlowRepository,
    Trex.Infrastructure.Evidence.EfTrafficFlowRepository>();
builder.Services.AddScoped<Trex.Application.Graph.IGlobalAssetCatalog,
    Trex.Infrastructure.Graph.EfGlobalAssetCatalog>();
builder.Services.AddScoped<Trex.Application.Governance.IGlobalApprovalQuery,
    Trex.Infrastructure.Governance.EfGlobalApprovalQuery>();
builder.Services.AddScoped<Trex.Application.Governance.IInterceptionRuleStore,
    Trex.Infrastructure.Governance.EfInterceptionRuleStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<Trex.Application.Llm.ILlmRecordingCatalog,
    Trex.Infrastructure.Llm.EfLlmRecordingCatalog>();
builder.Services.AddScoped<Trex.Application.Chat.IChatRepository,
    Trex.Infrastructure.Chat.EfChatRepository>();
builder.Services.AddScoped<Trex.Application.Chat.IChatReferenceResolver,
    Trex.Infrastructure.Chat.EfChatReferenceResolver>();
builder.Services.AddScoped<Trex.Application.Chat.ChatService>();
builder.Services.AddScoped<Trex.Application.Tools.IToolExecutionCatalog,
    Trex.Infrastructure.Tools.EfToolExecutionCatalog>();
builder.Services.AddSingleton(new Trex.Application.Workspace.WorkspaceBrowseOptions
{
    RootDirectory = builder.Configuration["Workspace:RootDirectory"] ?? string.Empty
});
builder.Services.AddScoped<Trex.Application.Workspace.IWorkspaceBrowserService,
    Trex.Infrastructure.Workspace.LocalWorkspaceBrowserService>();
builder.Services.AddSingleton<Trex.Application.Evidence.ISharedBrowserLockStore,
    Trex.Infrastructure.Evidence.InMemorySharedBrowserLockStore>();
builder.Services.AddScoped<Trex.Application.Registry.ISystemRegistryStore,
    Trex.Infrastructure.Registry.EfSystemRegistryStore>();
builder.Services.AddScoped<Trex.Application.Graph.IAssetSyncService,
    Trex.Infrastructure.Graph.EfAssetSyncService>();
builder.Services.AddScoped<Trex.Application.Llm.ILlmAdminService,
    Trex.Infrastructure.Llm.EfLlmAdminService>();
builder.Services.AddScoped<Trex.Application.SystemSettings.ISystemSettingsService,
    Trex.Infrastructure.SystemSettings.EfSystemSettingsService>();
builder.Services.AddScoped<Trex.Application.Integrations.Webhooks.IWebhookSubscriptionRepository,
    Trex.Infrastructure.Integrations.Webhooks.EfWebhookSubscriptionRepository>();
builder.Services.AddScoped<Trex.Application.Integrations.Siem.ISiemConfigurationRepository,
    Trex.Infrastructure.Integrations.Siem.EfSiemConfigurationRepository>();
builder.Services.AddScoped<Trex.Application.Integrations.ITicketConnectionRepository,
    Trex.Infrastructure.Integrations.EfTicketConnectionRepository>();
builder.Services.AddScoped<Trex.Application.Findings.FindingService>();
builder.Services.AddScoped<Trex.Application.Findings.FindingRetestService>();
builder.Services.AddTrexDataProtection(builder.Configuration);
builder.Services.AddScoped<Trex.Application.Credentials.ICredentialStore,
    Trex.Infrastructure.Governance.EfCredentialStore>();
builder.Services.AddScoped<Trex.Application.Evidence.IBrowserCaptureSessionStore,
    Trex.Infrastructure.Evidence.EfBrowserCaptureSessionStore>();

builder.Services.AddSingleton<Trex.Api.Identity.LoginAttemptLimiter>();
builder.Services.AddSingleton<Trex.Api.Mcp.McpRequestLimiter>();
builder.Services.AddTrexIdentity(
    builder.Configuration.GetSection("Auth:Session").Get<Trex.Application.Identity.SessionOptions>()
        ?? new Trex.Application.Identity.SessionOptions());
builder.Services.AddScoped<Trex.Application.Reporting.IPdfRenderer,
    Trex.Infrastructure.Reporting.SimplePdfRenderer>();
builder.Services.AddScoped<Trex.Application.Reporting.ReportService>();

var wrappingKey = builder.Configuration["Security:WrappingKeyBase64"];
var wrappingKeyId = builder.Configuration["Security:WrappingKeyId"] ?? "local-v1";
var evidenceKey = builder.Configuration["Evidence:EncryptionKeyBase64"];
var evidenceKeyId = builder.Configuration["Evidence:EncryptionKeyId"] ?? "evidence-v1";
var archiveRoot = builder.Configuration["Archive:RootDirectory"];
if (!string.IsNullOrWhiteSpace(wrappingKey)
    && !string.IsNullOrWhiteSpace(evidenceKey)
    && !string.IsNullOrWhiteSpace(archiveRoot))
{
    builder.Services.AddTrexSecrets(
        new AesKekWrappingKeyProvider(
            new Dictionary<string, string> { [wrappingKeyId] = wrappingKey }, wrappingKeyId));
    builder.Services.AddTrexEvidence(new EvidenceServiceOptions
    {
        Encryption = new EvidenceEncryptionOptions
        {
            KeyId = evidenceKeyId,
            Base64Key = evidenceKey
        }
    });
    builder.Services.AddTrexArchives(new LocalArchiveOptions { RootDirectory = archiveRoot });
    builder.Services.AddTrexRetention();
}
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
builder.Services.AddScoped<Trex.Application.Agent.WebAssessmentResultIngestor>();
var assessmentRunner = new Trex.Application.Agent.AssessmentRunnerOptions
{
    Enabled = builder.Configuration.GetValue("AssessmentRunner:Enabled", false),
    PollIntervalSeconds = builder.Configuration.GetValue("AssessmentRunner:PollIntervalSeconds", 5),
    AllowDeterministicFallback = builder.Configuration.GetValue(
        "AssessmentRunner:AllowDeterministicFallback", true)
};
builder.Services.AddSingleton(assessmentRunner);
if (assessmentRunner.Enabled)
{
    builder.Services.AddHostedService<Trex.Infrastructure.Agent.EngagementRunnerHostedService>();
}
builder.Services.AddTrexTraces();
builder.Services.AddHealthChecks();

// Allowlist-only CORS for the decoupled SPA (ADR 0046). When no origins are
// configured no CORS policy is registered or applied, so no CORS headers are
// emitted (fail closed). Origins are never combined with a wildcard.
var spaOrigins = SpaCorsOrigins.GetAllowedOrigins(builder.Configuration);
if (spaOrigins.Count > 0)
{
    builder.Services.AddCors(cors =>
    {
        cors.AddPolicy(
            "TrexSpa",
            policy => policy
                .WithOrigins([.. spaOrigins])
                .AllowCredentials()
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
                .WithHeaders("Content-Type", "X-Actor-Id", "X-Tenant-Id", "X-Requested-With")
                .WithExposedHeaders("Content-Disposition"));
    });
}

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GovernanceExceptionHandler>();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Only explicit proxies are trusted; the default stays loopback-only so a direct
    // client cannot spoof X-Forwarded-For and dodge or poison the login limits.
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 1;
    var forwarded = builder.Configuration.GetSection("ForwardedHeaders");
    foreach (var proxy in forwarded.GetSection("KnownProxies").Get<string[]>() ?? [])
    {
        if (System.Net.IPAddress.TryParse(proxy, out var address))
        {
            options.KnownProxies.Add(address);
        }
    }

    foreach (var network in forwarded.GetSection("KnownNetworks").Get<string[]>() ?? [])
    {
        var parts = network.Split('/');
        if (parts.Length == 2
            && System.Net.IPAddress.TryParse(parts[0], out var prefix)
            && int.TryParse(parts[1], out var length))
        {
            options.KnownIPNetworks.Add(new System.Net.IPNetwork(prefix, length));
        }
    }
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

if (DataProtectionSetup.IsEphemeral(builder.Configuration) && !app.Environment.IsDevelopment())
{
    DataProtectionSetup.LogEphemeralKeyRing(app.Logger, DataProtectionSetup.KeysDirectorySetting);
}

await app.Services.MigrateTrexDatabaseAsync();

app.UseExceptionHandler();
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    // Direct API responses are never cacheable and never sniffed as another type.
    context.Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
    context.Response.Headers[HeaderNames.CacheControl] = "no-store";
    await next(context);
});
if (spaOrigins.Count > 0)
{
    app.UseCors("TrexSpa");
}

app.UseMiddleware<SpaOriginGuardMiddleware>();
app.UseMiddleware<IdentitySessionMiddleware>();
app.Use(async (context, next) =>
{
    var tenant = context.RequestServices.GetRequiredService<Trex.Application.Identity.ITenantContext>();
    if (context.Items[IdentityEndpoints.UserItemKey] is Trex.Application.Identity.AuthenticatedUser user)
    {
        tenant.SetTenant(user.TenantId);
    }
    else if (app.Configuration.GetValue("Auth:AllowHeaderFallback", false)
        && Trex.Api.Governance.ApiCaller.TryRead(context) is { } caller)
    {
        // Identity headers decide the tenant only when the development fallback is on.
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
app.MapAccountAdminEndpoints();
app.MapAgentKeyAdminEndpoints();
if (app.Configuration.GetValue("Mcp:Enabled", true))
{
    app.MapMcpEndpoints();
}
app.MapExportEndpoints();
app.MapTrafficEndpoints();
app.MapChatEndpoints();
app.MapOpsEndpoints();
app.MapSystemRegistryEndpoints();
app.MapSystemConsoleEndpoints();
app.MapLlmAdminEndpoints();
app.MapAssetSyncEndpoints();

app.Run();

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program
{
}