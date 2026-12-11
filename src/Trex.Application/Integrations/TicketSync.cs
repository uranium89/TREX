using Trex.Application.Audit;
using Trex.Application.Findings;
using Trex.Application.Identity;
using Trex.Application.Security;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Findings;

namespace Trex.Application.Integrations;

public enum TicketProvider
{
    Jira,
    ServiceNow
}

public sealed record TicketConnection(
    string TenantId,
    TicketProvider Provider,
    string BaseUrl,
    string ProjectKey,
    string TokenSecretName,
    bool IsEnabled);

public sealed record TicketRequest(
    Guid FindingId,
    string Title,
    string Description,
    string Severity,
    string Status,
    IReadOnlyList<string> EvidenceReferences);

public sealed record TicketResult(string ExternalId, string Url);

public sealed class TicketConnectorException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface ITicketConnector
{
    Task<TicketResult> CreateAsync(
        TicketConnection connection,
        string token,
        TicketRequest request,
        CancellationToken cancellationToken = default);
}

public interface ITicketConnectionRepository
{
    Task<IReadOnlyList<TicketConnection>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(TicketConnection connection, CancellationToken cancellationToken = default);
}

public sealed record TicketLink(
    string TenantId,
    Guid FindingId,
    TicketProvider Provider,
    string ExternalId,
    string Url,
    DateTimeOffset CreatedAtUtc);

public interface ITicketLinkRepository
{
    Task<TicketLink?> FindAsync(
        string tenantId,
        Guid findingId,
        TicketProvider provider,
        CancellationToken cancellationToken = default);

    Task AddAsync(TicketLink link, CancellationToken cancellationToken = default);
}

public interface ITicketTokenSource
{
    Task<string> GetAsync(
        AuthenticatedUser user,
        string tenantId,
        string secretName,
        string correlationId,
        CancellationToken cancellationToken = default);
}

public sealed class SecretTicketTokenSource(SecretService secrets) : ITicketTokenSource
{
    public Task<string> GetAsync(
        AuthenticatedUser user,
        string tenantId,
        string secretName,
        string correlationId,
        CancellationToken cancellationToken = default) =>
        secrets.GetAsync(user, tenantId, secretName, correlationId, cancellationToken);
}

public sealed record TicketSyncResult(
    Guid FindingId,
    TicketProvider Provider,
    string ExternalId,
    string Url,
    bool AlreadyLinked,
    int Attempts);

/// <summary>
/// Creates one remediation ticket per finding/provider, with bounded retries, least-privilege
/// token lookup, tenant/capability checks, and audit. Evidence content is never sent; only
/// evidence references are included.
/// </summary>
public sealed class TicketSyncService
{
    private const int MaxAttempts = 3;

    private readonly IFindingRepository _findings;
    private readonly ITicketConnectionRepository _connections;
    private readonly ITicketLinkRepository _links;
    private readonly ITicketConnector _connector;
    private readonly ITicketTokenSource _tokens;
    private readonly IAuthorizationService _authorization;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public TicketSyncService(
        IFindingRepository findings,
        ITicketConnectionRepository connections,
        ITicketLinkRepository links,
        ITicketConnector connector,
        ITicketTokenSource tokens,
        IAuthorizationService authorization,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _links = links ?? throw new ArgumentNullException(nameof(links));
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<TicketSyncResult> SyncAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid findingId,
        TicketProvider provider,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ManageIntegrations);
        TenantGuard.Ensure(_tenant, tenantId);

        var finding = await _findings.FindAsync(tenantId, findingId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new TicketConnectorException("Finding does not exist.");
        var connection = (await _connections.ListAsync(tenantId, cancellationToken)
                .ConfigureAwait(false))
            .FirstOrDefault(item => item.Provider == provider && item.IsEnabled)
            ?? throw new TicketConnectorException($"No enabled {provider} connection is configured.");

        var existing = await _links
            .FindAsync(tenantId, findingId, provider, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return new TicketSyncResult(
                findingId, provider, existing.ExternalId, existing.Url, AlreadyLinked: true, 0);
        }

        var token = await _tokens
            .GetAsync(user, tenantId, connection.TokenSecretName, correlationId, cancellationToken)
            .ConfigureAwait(false);
        var request = new TicketRequest(
            finding.Id,
            finding.Title,
            $"Finding: {finding.Summary}\nOriginal claim: {finding.OriginalClaim}\n"
            + $"Severity (CVSS v4): {finding.CvssScore:0.0}\nStatus: {finding.Status}\n"
            + $"Asset: {finding.AffectedHost}:{finding.AffectedPort}\n"
            + "Evidence references:\n"
            + string.Join('\n', finding.Evidence.Select(reference =>
                $"- evidence:{reference.EvidenceId:D}:{reference.Direction}")),
            finding.CvssScore.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
            finding.Status.ToString(),
            finding.Evidence.Select(reference =>
                $"evidence:{reference.EvidenceId:D}:{reference.Direction}").ToArray());

        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                var result = await _connector
                    .CreateAsync(connection, token, request, cancellationToken)
                    .ConfigureAwait(false);
                var now = _clock.UtcNow;
                await _links.AddAsync(
                    new TicketLink(tenantId, findingId, provider, result.ExternalId, result.Url, now),
                    cancellationToken).ConfigureAwait(false);
                await AuditAsync(
                    tenantId, user, "integration.ticket.created",
                    $"Created {provider} ticket {result.ExternalId} for finding {findingId:D}; attempts={attempts}.",
                    correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
                return new TicketSyncResult(
                    findingId, provider, result.ExternalId, result.Url, AlreadyLinked: false, attempts);
            }
            catch (TicketConnectorException) when (attempts < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempts), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TicketConnectorException exception)
            {
                await AuditAsync(
                    tenantId, user, "integration.ticket.failed",
                    $"Failed to create {provider} ticket for finding {findingId:D} after {attempts} attempts: {exception.Message}",
                    correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        AuthenticatedUser user,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = user.Subject,
                ActorCategory = AuditActorCategory.Human,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}

/// <summary>Jira/ServiceNow HTTP connector using tenant-scoped base URLs and bearer tokens.</summary>
public sealed class HttpTicketConnector(HttpClient client) : ITicketConnector
{
    public async Task<TicketResult> CreateAsync(
        TicketConnection connection,
        string token,
        TicketRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var (path, payload) = connection.Provider switch
        {
            TicketProvider.Jira => (
                "/rest/api/3/issue",
                (object)new
                {
                    fields = new
                    {
                        project = new { key = connection.ProjectKey },
                        summary = request.Title,
                        description = request.Description,
                        issuetype = new { name = "Task" }
                    }
                }),
            TicketProvider.ServiceNow => (
                "/api/now/table/incident",
                (object)new
                {
                    short_description = request.Title,
                    description = request.Description,
                    category = "Security",
                    severity = request.Severity
                }),
            _ => throw new TicketConnectorException("Unsupported ticket provider.")
        };

        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            $"{connection.BaseUrl.TrimEnd('/')}{path}")
        {
            Content = System.Net.Http.Json.JsonContent.Create(payload)
        };
        message.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            throw new TicketConnectorException("The ticket provider is unavailable.", exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new TicketConnectorException(
                    $"The ticket provider returned status {(int)response.StatusCode}.");
            }

            using var document = System.Text.Json.JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            var id = connection.Provider == TicketProvider.Jira
                ? document.RootElement.GetProperty("key").GetString()
                : document.RootElement.GetProperty("result")
                    .GetProperty("sys_id").GetString();
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new TicketConnectorException("The ticket provider returned no identifier.");
            }

            var url = connection.Provider == TicketProvider.Jira
                ? $"{connection.BaseUrl.TrimEnd('/')}/browse/{id}"
                : $"{connection.BaseUrl.TrimEnd('/')}/nav_to.do?uri=incident.do?sys_id={id}";
            return new TicketResult(id, url);
        }
    }
}