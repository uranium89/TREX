using Microsoft.EntityFrameworkCore;

using Trex.Domain.Evidence;
using Trex.Infrastructure.Evidence;

namespace Trex.Infrastructure.Tests.Evidence;

[Collection(PostgresTestGroup.Name)]
public sealed class BrowserCaptureSessionStoreTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Sessions_are_persisted_and_stopped_sessions_are_not_active()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var session = BrowserCaptureSession.Create(
            Guid.NewGuid(), "tenant-a", engagementId, "app.lab.example", 443, "operator-1", Now);

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var store = new EfBrowserCaptureSessionStore(context);
            await store.AddAsync(session);
            var active = await store.FindActiveAsync("tenant-a", engagementId);
            Assert.NotNull(active);
            Assert.Equal("app.lab.example", active.TargetHost);
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var store = new EfBrowserCaptureSessionStore(context);
            var loaded = await store.FindAsync("tenant-a", session.Id);
            Assert.NotNull(loaded);
            loaded.Stop("operator-1", Now.AddMinutes(5), "done", revoked: false);
            await store.SaveAsync(loaded, expectedRevision: 0);
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var store = new EfBrowserCaptureSessionStore(context);
            var loaded = await store.FindAsync("tenant-a", session.Id);
            Assert.NotNull(loaded);
            Assert.Equal(BrowserCaptureState.Stopped, loaded.State);
            Assert.Null(await store.FindActiveAsync("tenant-a", engagementId));
            Assert.Null(await store.FindAsync("tenant-b", session.Id));
        }
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}