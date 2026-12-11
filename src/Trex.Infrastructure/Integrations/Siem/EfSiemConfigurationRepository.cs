using Microsoft.EntityFrameworkCore;

using Trex.Application.Integrations.Siem;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Integrations.Siem;

public sealed class SiemConfigurationRecord
{
    public string TenantId { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public SiemFormat Format { get; set; }
    public string Endpoint { get; set; } = string.Empty;
    public string? TokenSecretName { get; set; }

    public SiemConfiguration ToDomain() =>
        new(TenantId, IsEnabled, Format, Endpoint, TokenSecretName);

    public static SiemConfigurationRecord FromDomain(SiemConfiguration configuration) => new()
    {
        TenantId = configuration.TenantId,
        IsEnabled = configuration.IsEnabled,
        Format = configuration.Format,
        Endpoint = configuration.Endpoint,
        TokenSecretName = configuration.TokenSecretName
    };
}

public sealed class EfSiemConfigurationRepository(TrexDbContext dbContext)
    : ISiemConfigurationRepository
{
    public async Task<SiemConfiguration?> FindAsync(
        string tenantId, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.SiemConfigurations
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.TenantId == tenantId, cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task SaveAsync(
        SiemConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.SiemConfigurations
            .FirstOrDefaultAsync(item => item.TenantId == configuration.TenantId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            dbContext.SiemConfigurations.Add(SiemConfigurationRecord.FromDomain(configuration));
        }
        else
        {
            record.IsEnabled = configuration.IsEnabled;
            record.Format = configuration.Format;
            record.Endpoint = configuration.Endpoint;
            record.TokenSecretName = configuration.TokenSecretName;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}