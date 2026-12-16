using Microsoft.EntityFrameworkCore;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Identity;
using Trex.Infrastructure.Identity;

namespace Trex.Infrastructure.Tests.Identity;

[Collection(PostgresTestGroup.Name)]
public sealed class AccountLifecycleTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
    private const string Password = "Trex-Harbor-Cobalt-9!";
    private static readonly ActorContext Admin = new("admin-1", AuditActorCategory.Human);

    [Fact]
    public async Task Disable_revokes_sessions_and_blocks_login()
    {
        var harness = await CreateHarnessAsync();
        var account = await harness.CreateAsync("operator@example.com", [TrexRole.Operator]);
        var ticket = await harness.Sessions.CreateAsync(AuthenticatedUser.Create(
            account.Id.ToString("D"), account.TenantId, account.Roles, account.DisplayName));

        await harness.Service.DisableAsync(
            account.TenantId, account.Id, Admin, "corr");

        Assert.Null(await harness.Sessions.ValidateAsync(ticket.Token));
        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("operator@example.com", Password, Now));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "account.disabled");
    }

    [Fact]
    public async Task Unlock_clears_lockout_and_enable_restores_login()
    {
        var harness = await CreateHarnessAsync();
        var account = await harness.CreateAsync("locked@example.com", [TrexRole.Operator]);
        for (var i = 0; i < 5; i++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
                harness.Service.VerifyCredentialsAsync("locked@example.com", "Wrong-Pass-9!", Now));
        }

        await harness.Service.UnlockAsync(account.TenantId, account.Id, Admin, "corr");
        Assert.NotNull(await harness.Service.VerifyCredentialsAsync(
            "locked@example.com", Password, Now.AddMinutes(1)));

        await harness.Service.DisableAsync(account.TenantId, account.Id, Admin, "corr");
        await harness.Service.EnableAsync(account.TenantId, account.Id, Admin, "corr");
        Assert.NotNull(await harness.Service.VerifyCredentialsAsync(
            "locked@example.com", Password, Now.AddMinutes(2)));
    }

    [Fact]
    public async Task Last_admin_cannot_be_demoted_or_disabled()
    {
        var harness = await CreateHarnessAsync();
        var first = await harness.CreateAsync("admin-one@example.com", [TrexRole.Admin]);
        var second = await harness.CreateAsync("admin-two@example.com", [TrexRole.Admin]);

        await harness.Service.SetRolesAsync(
            first.TenantId, first.Id, new HashSet<TrexRole> { TrexRole.Operator }, Admin, "corr");
        await Assert.ThrowsAsync<LastAdminException>(() =>
            harness.Service.SetRolesAsync(
                second.TenantId, second.Id, new HashSet<TrexRole> { TrexRole.Operator }, Admin, "corr"));
        await Assert.ThrowsAsync<LastAdminException>(() =>
            harness.Service.DisableAsync(second.TenantId, second.Id, Admin, "corr"));
    }

    [Fact]
    public async Task Reset_token_is_single_use_and_revokes_sessions()
    {
        var harness = await CreateHarnessAsync();
        var account = await harness.CreateAsync("reset@example.com", [TrexRole.Operator]);
        var ticket = await harness.Sessions.CreateAsync(AuthenticatedUser.Create(
            account.Id.ToString("D"), account.TenantId, account.Roles, account.DisplayName));

        var (token, expires) = await harness.Service.IssuePasswordResetAsync(
            account.TenantId, account.Id, Admin, "corr");
        Assert.True(expires > Now);

        await harness.Service.ResetPasswordAsync(
            token, "Trex-Harbor-Cobalt-8!", Admin, "corr-reset");

        Assert.Null(await harness.Sessions.ValidateAsync(ticket.Token));
        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("reset@example.com", Password, Now));
        Assert.NotNull(await harness.Service.VerifyCredentialsAsync(
            "reset@example.com", "Trex-Harbor-Cobalt-8!", Now));

        await Assert.ThrowsAsync<InvalidResetTokenException>(() =>
            harness.Service.ResetPasswordAsync(token, "Trex-Harbor-Cobalt-7!", Admin, "corr-again"));
    }

    [Fact]
    public async Task Issuing_a_new_reset_token_voids_the_older_one()
    {
        var harness = await CreateHarnessAsync();
        var account = await harness.CreateAsync("reset-old@example.com", [TrexRole.Operator]);

        var (older, _) = await harness.Service.IssuePasswordResetAsync(
            account.TenantId, account.Id, Admin, "corr-1");
        var (newer, _) = await harness.Service.IssuePasswordResetAsync(
            account.TenantId, account.Id, Admin, "corr-2");

        await Assert.ThrowsAsync<InvalidResetTokenException>(() =>
            harness.Service.ResetPasswordAsync(older, "Trex-Harbor-Cobalt-8!", Admin, "corr-old"));
        await harness.Service.ResetPasswordAsync(newer, "Trex-Harbor-Cobalt-8!", Admin, "corr-new");
    }

    [Fact]
    public async Task Only_one_parallel_redemption_of_a_token_succeeds()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        var setup = await CreateHarnessAsync(connectionString);
        var account = await setup.CreateAsync("reset-race@example.com", [TrexRole.Operator]);
        var (token, _) = await setup.Service.IssuePasswordResetAsync(
            account.TenantId, account.Id, Admin, "corr");

        var services = new List<AccountService> { setup.Service };
        for (var i = 0; i < 5; i++)
        {
            services.Add((await CreateHarnessAsync(connectionString)).Service);
        }

        var results = await Task.WhenAll(services.Select(async (service, index) =>
        {
            try
            {
                await service.ResetPasswordAsync(
                    token, $"Trex-Harbor-Cobalt-{index}!", Admin, $"corr-{index}");
                return true;
            }
            catch (InvalidResetTokenException)
            {
                return false;
            }
        }));

        Assert.Equal(1, results.Count(succeeded => succeeded));
    }

    private async Task<Harness> CreateHarnessAsync(string? connectionString = null)
    {
        connectionString ??= await fixture.CreateDatabaseAsync();
        var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var audit = new CapturingAuditLog();
        var clock = new FixedClock();
        var sessions = new SessionService(new InMemoryAuthSessionStore(), clock);
        var service = new AccountService(
            new EfAccountRepository(context),
            new AuditService(audit, clock),
            clock,
            sessions,
            new EfPasswordResetTokenRepository(context));
        return new Harness(service, sessions, audit);
    }

    private sealed record Harness(
        AccountService Service,
        SessionService Sessions,
        CapturingAuditLog Audit)
    {
        public Task<Account> CreateAsync(string email, TrexRole[] roles) =>
            Service.CreateAsync(
                "tenant-a", email, "Lifecycle Test", Password, roles, Admin, "corr-create");
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId, Entries.Count, draft.EngagementId, draft.ActorId,
                draft.ActorCategory, draft.Action, draft.OccurredAtUtc, draft.CorrelationId,
                draft.Outcome, draft.Reason, AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}