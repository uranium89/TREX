using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Integrations;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Integrations;

public sealed class TicketConnectionRecord
{
    public string TenantId { get; set; } = string.Empty;
    public TicketProvider Provider { get; set; }
    public string BaseUrl { get; set; } = string.Empty;
    public string ProjectKey { get; set; } = string.Empty;
    public string TokenSecretName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }

    public TicketConnection ToDomain() =>
        new(TenantId, Provider, BaseUrl, ProjectKey, TokenSecretName, IsEnabled);

    public static TicketConnectionRecord FromDomain(TicketConnection connection) => new()
    {
        TenantId = connection.TenantId,
        Provider = connection.Provider,
        BaseUrl = connection.BaseUrl,
        ProjectKey = connection.ProjectKey,
        TokenSecretName = connection.TokenSecretName,
        IsEnabled = connection.IsEnabled
    };
}

public sealed class TicketLinkRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid FindingId { get; set; }
    public TicketProvider Provider { get; set; }
    public string ExternalId { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public static TicketLinkRecord FromDomain(TicketLink link) => new()
    {
        TenantId = link.TenantId,
        FindingId = link.FindingId,
        Provider = link.Provider,
        ExternalId = link.ExternalId,
        Url = link.Url,
        CreatedAtUtc = link.CreatedAtUtc
    };

    public TicketLink ToDomain() =>
        new(TenantId, FindingId, Provider, ExternalId, Url, CreatedAtUtc);
}

public sealed class EfTicketConnectionRepository(TrexDbContext dbContext)
    : ITicketConnectionRepository
{
    public async Task<IReadOnlyList<TicketConnection>> ListAsync(
        string tenantId, CancellationToken cancellationToken = default)
    {
        var records = await dbContext.TicketConnections
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(
        TicketConnection connection, CancellationToken cancellationToken = default)
    {
        dbContext.TicketConnections.Add(TicketConnectionRecord.FromDomain(connection));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class EfTicketLinkRepository(TrexDbContext dbContext) : ITicketLinkRepository
{
    public async Task<TicketLink?> FindAsync(
        string tenantId, Guid findingId, TicketProvider provider,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.TicketLinks
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId
                    && item.FindingId == findingId
                    && item.Provider == provider,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task AddAsync(TicketLink link, CancellationToken cancellationToken = default)
    {
        dbContext.TicketLinks.Add(TicketLinkRecord.FromDomain(link));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

public static class IntegrationServiceCollectionExtensions
{
    public static IServiceCollection AddTrexIntegrations(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        services.AddScoped<ITicketConnectionRepository, EfTicketConnectionRepository>();
        services.AddScoped<ITicketLinkRepository, EfTicketLinkRepository>();
        services.AddScoped<ITicketConnector, HttpTicketConnector>();
        services.AddScoped<ITicketTokenSource, SecretTicketTokenSource>();
        services.AddScoped<TicketSyncService>();
        return services;
    }
}