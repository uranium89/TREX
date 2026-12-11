using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Infrastructure.Governance;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class ActionPolicyRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Policy_round_trips_and_updates_with_concurrency_guard()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfActionPolicyRepository(context);
        var engagementId = Guid.NewGuid();
        var policy = ActionPolicy.Create("tenant-a", engagementId, Modes(ApprovalMode.RequireApproval), Now, "human-1");
        await repository.AddAsync(policy);

        var found = await repository.FindAsync("tenant-a", engagementId);
        Assert.Equal(ApprovalMode.RequireApproval, found!.ModeFor(ActionClass.ActiveRead));
        Assert.Null(await repository.FindAsync("tenant-b", engagementId));

        var updated = found.Update(Modes(ApprovalMode.Forbid), Now.AddMinutes(1), "human-2");
        await repository.SaveAsync(updated, expectedRevision: 0);

        var stored = await repository.FindAsync("tenant-a", engagementId);
        Assert.Equal(2, stored!.Version);
        Assert.Equal(ApprovalMode.Forbid, stored.ModeFor(ActionClass.ActiveRead));

        await Assert.ThrowsAsync<ActionPolicyConcurrencyException>(
            () => repository.SaveAsync(updated, expectedRevision: 0));
    }

    [Fact]
    public async Task Approval_round_trips_and_consumes()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfApprovalRepository(context);
        var engagementId = Guid.NewGuid();
        var approval = ApprovalRequest.Create(
            "tenant-a",
            engagementId,
            "http.post",
            ActionClass.ActiveRead,
            "app.lab.example",
            443,
            "human-1",
            "reason",
            Now,
            Now.AddMinutes(30));
        await repository.AddAsync(approval);

        var pending = await repository.ListPendingAsync("tenant-a", engagementId);
        Assert.Single(pending);

        var loaded = await repository.FindAsync("tenant-a", approval.Id);
        loaded!.Approve("reviewer-1", AuditActorCategory.Human, Now, "ok");
        await repository.SaveAsync(loaded, expectedRevision: 0);

        var approved = await repository.FindAsync("tenant-a", approval.Id);
        Assert.Equal(ApprovalStatus.Approved, approved!.Status);

        approved.Consume(Now.AddMinutes(1));
        await repository.SaveAsync(approved, expectedRevision: 1);

        var consumed = await repository.FindAsync("tenant-a", approval.Id);
        Assert.Equal(ApprovalStatus.Consumed, consumed!.Status);
        Assert.Empty(await repository.ListPendingAsync("tenant-a", engagementId));
        Assert.Null(await repository.FindAsync("tenant-b", approval.Id));
    }

    [Fact]
    public async Task Concurrent_approval_consumption_is_rejected()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var setupContext = PostgresFixture.CreateDbContext(connectionString);
        var setup = new EfApprovalRepository(setupContext);
        var approval = ApprovalRequest.Create(
            "tenant-a",
            Guid.NewGuid(),
            "http.post",
            ActionClass.ActiveRead,
            "app.lab.example",
            443,
            "human-1",
            "reason",
            Now,
            Now.AddMinutes(30));
        approval.Approve("reviewer-1", AuditActorCategory.Human, Now, "ok");
        await setup.AddAsync(approval);

        await using var firstContext = PostgresFixture.CreateDbContext(connectionString);
        await using var secondContext = PostgresFixture.CreateDbContext(connectionString);
        var first = await new EfApprovalRepository(firstContext).FindAsync("tenant-a", approval.Id);
        var second = await new EfApprovalRepository(secondContext).FindAsync("tenant-a", approval.Id);

        first!.Consume(Now.AddMinutes(1));
        second!.Consume(Now.AddMinutes(1));

        await new EfApprovalRepository(firstContext).SaveAsync(first, expectedRevision: 1);

        await Assert.ThrowsAsync<ApprovalConcurrencyException>(
            () => new EfApprovalRepository(secondContext).SaveAsync(second, expectedRevision: 1));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static Dictionary<ActionClass, ApprovalMode> Modes(ApprovalMode activeRead) => new()
    {
        [ActionClass.Passive] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveRead] = activeRead,
        [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
        [ActionClass.Destructive] = ApprovalMode.RequireApproval
    };
}