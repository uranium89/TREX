using Microsoft.EntityFrameworkCore;

using Trex.Application.Agent;
using Trex.Domain.Agent;
using Trex.Infrastructure.Agent;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class TraceRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Traces_are_bounded_scoped_and_paginated()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfTraceRepository(context);

        for (var index = 0; index < 3; index++)
        {
            await repository.AddAsync(ExecutionTrace.Create(
                "tenant-a", engagementId, Guid.NewGuid(), "worker-1", "http.get",
                TraceSource.Tool, TraceOutcome.Allowed, $"trace {index}", "p",
                Now.AddMinutes(index), TimeSpan.FromDays(30)));
        }

        var first = await repository.SearchAsync(
            "tenant-a", engagementId, new TraceSearchQuery(), limit: 2);
        var second = await repository.SearchAsync(
            "tenant-a", engagementId,
            new TraceSearchQuery(Before: first.Items[^1].CreatedAtUtc), limit: 2);

        Assert.Equal(2, first.Items.Count);
        Assert.True(first.HasMore);
        Assert.Single(second.Items);
        Assert.Empty((await repository.SearchAsync(
            "tenant-b", engagementId, new TraceSearchQuery(), limit: 10)).Items);
    }

    [Fact]
    public async Task Expired_traces_can_be_purged()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfTraceRepository(context);
        var expired = ExecutionTrace.Create(
            "tenant-a", engagementId, null, "worker-1", "tool", TraceSource.Tool,
            TraceOutcome.Info, "old", "p", Now.AddDays(-40), TimeSpan.FromDays(30));
        var live = ExecutionTrace.Create(
            "tenant-a", engagementId, null, "worker-1", "tool", TraceSource.Tool,
            TraceOutcome.Info, "new", "p", Now, TimeSpan.FromDays(30));
        await repository.AddAsync(expired);
        await repository.AddAsync(live);

        var removed = await repository.PurgeExpiredAsync("tenant-a", engagementId, Now);

        Assert.Equal(1, removed);
        Assert.Null(await repository.GetAsync("tenant-a", engagementId, expired.Id));
        Assert.NotNull(await repository.GetAsync("tenant-a", engagementId, live.Id));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}