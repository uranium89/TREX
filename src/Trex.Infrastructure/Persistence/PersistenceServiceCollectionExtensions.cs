using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Trex.Infrastructure.Persistence;

/// <summary>Composition helpers for the PostgreSQL persistence baseline.</summary>
public static class PersistenceServiceCollectionExtensions
{
    private static readonly Action<ILogger, Exception?> LogMigrationDisabled =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(2, "DatabaseAutoMigrationDisabled"),
            "Database auto-migration is disabled; skipping startup migration.");

    public static IServiceCollection AddTrexPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Trex");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Trex must be configured. Set it through the environment or a secret store, never in source.");
        }

        var options = new DatabaseOptions
        {
            AutoMigrate = configuration.GetValue("Database:AutoMigrate", defaultValue: true),
            MigrationLockTimeoutSeconds = configuration.GetValue(
                "Database:MigrationLockTimeoutSeconds",
                defaultValue: 30)
        };

        services.AddSingleton(options);
        services.AddDbContext<TrexDbContext>(dbContextOptions =>
            dbContextOptions.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly(typeof(TrexDbContext).Assembly.FullName)));
        services.AddScoped<IDatabaseMigrator, PostgresDatabaseMigrator>();
        services.AddScoped<Trex.Application.Persistence.IUnitOfWork, EfUnitOfWork>();

        return services;
    }

    /// <summary>
    /// Applies migrations once per process start when <c>Database:AutoMigrate</c> is true.
    /// Safe to call from multiple replicas because the migrator uses a PostgreSQL advisory lock.
    /// </summary>
    public static async Task MigrateTrexDatabaseAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DatabaseOptions>();

        if (!options.AutoMigrate)
        {
            var logger = scope.ServiceProvider
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(PersistenceServiceCollectionExtensions));
            LogMigrationDisabled(logger, null);
            return;
        }

        var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();
        await migrator.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }
}