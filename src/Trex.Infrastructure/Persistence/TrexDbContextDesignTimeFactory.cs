using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Trex.Infrastructure.Persistence;

/// <summary>
/// Design-time factory used by <c>dotnet ef</c>. It never connects to the database when
/// generating migrations; set <c>ConnectionStrings__Trex</c> for design-time commands that
/// need a live database.
/// </summary>
public sealed class TrexDbContextDesignTimeFactory : IDesignTimeDbContextFactory<TrexDbContext>
{
    public TrexDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Trex")
            ?? "Host=localhost;Database=trex_design;Username=trex";

        var options = new DbContextOptionsBuilder<TrexDbContext>()
            .UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly(typeof(TrexDbContext).Assembly.FullName))
            .Options;

        return new TrexDbContext(options);
    }
}