using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Archive;
using Trex.Application.Security;

namespace Trex.Infrastructure.Archive;

public static class ArchiveServiceCollectionExtensions
{
    public static IServiceCollection AddTrexArchives(
        this IServiceCollection services,
        LocalArchiveOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton<IArchiveStore>(new LocalFileArchiveStore(options));
        services.AddScoped<IArchiveRecordRepository, EfArchiveRecordRepository>();
        services.AddScoped<ArchiveService>();
        return services;
    }
}