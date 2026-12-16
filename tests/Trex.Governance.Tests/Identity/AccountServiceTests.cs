using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Identity;

namespace Trex.Governance.Tests.Identity;

public sealed class AccountServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Admin = new("admin-1", AuditActorCategory.Human);
    private const string Strong = "Trex-Harbor-Cobalt-9!";

    [Fact]
    public async Task Create_persists_hash_and_audits_without_password_material()
    {
        var harness = Create();
        var account = await harness.Service.CreateAsync(
            "tenant-a", "operator@example.com", "Operator One", Strong,
            [TrexRole.Operator], Admin, "corr");

        Assert.NotEqual(Strong, account.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success,
            PasswordHasher.Verify(Strong, account.PasswordHash));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "account.created");
        Assert.DoesNotContain(Strong, string.Join('\n', harness.Audit.Entries.Select(entry => entry.Reason)));
    }

    [Fact]
    public async Task Duplicate_email_is_rejected()
    {
        var harness = Create();
        await CreateAsync(harness);

        await Assert.ThrowsAsync<AccountAlreadyExistsException>(() =>
            harness.Service.CreateAsync(
                "tenant-b", "OPERATOR@example.com", "Other", Strong,
                [TrexRole.Operator], Admin, "corr"));
    }

    [Fact]
    public async Task Unknown_and_wrong_passwords_return_the_same_error()
    {
        var harness = Create();
        await CreateAsync(harness);

        var unknown = await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("nobody@example.com", Strong, Now));
        var wrong = await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("operator@example.com", "Wrong-Pass-9!", Now));

        Assert.Equal(unknown.Message, wrong.Message);
    }

    [Fact]
    public async Task Five_failures_lock_the_account_and_correct_password_is_denied()
    {
        var harness = Create();
        await CreateAsync(harness);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
                harness.Service.VerifyCredentialsAsync("operator@example.com", "Wrong-Pass-9!", Now));
        }

        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("operator@example.com", Strong, Now.AddMinutes(1)));
        var account = (await harness.Service.ListAsync("tenant-a")).Single();
        Assert.Equal(AccountStatus.Locked, account.Status);
    }

    [Fact]
    public async Task Disabled_account_cannot_authenticate()
    {
        var harness = Create();
        var account = await CreateAsync(harness);
        account.Disable(Now);
        await harness.Repository.SaveAsync(account, account.Revision - 1);

        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("operator@example.com", Strong, Now));
    }

    [Fact]
    public async Task Successful_login_resets_failures_and_audits()
    {
        var harness = Create();
        await CreateAsync(harness);
        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("operator@example.com", "Wrong-Pass-9!", Now));

        var account = await harness.Service.VerifyCredentialsAsync(
            "operator@example.com", Strong, Now.AddSeconds(5));

        Assert.Equal(0, account.FailedLoginCount);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "auth.login.succeeded");
    }

    [Fact]
    public async Task Change_password_requires_current_password_and_policy()
    {
        var harness = Create();
        var account = await CreateAsync(harness);

        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.ChangePasswordAsync(
                "tenant-a", account.Id, "Wrong-Pass-9!", "New-Strong-Pass-9!",
                Admin, "corr"));
        await Assert.ThrowsAsync<PasswordPolicyException>(() =>
            harness.Service.ChangePasswordAsync(
                "tenant-a", account.Id, Strong, "short", Admin, "corr"));

        await harness.Service.ChangePasswordAsync(
            "tenant-a", account.Id, Strong, "New-Strong-Pass-9!", Admin, "corr");
        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            harness.Service.VerifyCredentialsAsync("operator@example.com", Strong, Now));
        Assert.NotNull(await harness.Service.VerifyCredentialsAsync(
            "operator@example.com", "New-Strong-Pass-9!", Now));
    }

    private static Task<Account> CreateAsync(Harness harness) =>
        harness.Service.CreateAsync(
            "tenant-a", "operator@example.com", "Operator One", Strong,
            [TrexRole.Operator], Admin, "corr");

    [Fact]
    public async Task Account_mutations_name_the_affected_account()
    {
        var harness = Create();
        var account = await CreateAsync(harness);

        await harness.Service.DisableAsync("tenant-a", account.Id, Admin, "corr-disable");

        var entry = Assert.Single(harness.Audit.Entries, item => item.Action == "account.disabled");
        Assert.Contains(account.Id.ToString("D"), entry.Reason);
    }

    [Fact]
    public async Task Revoke_sessions_audits_the_account_and_revoked_count()
    {
        var clock = new FixedClock();
        var audit = new CapturingAuditLog();
        var repository = new FakeAccountRepository();
        var sessions = new SessionService(new InMemoryAuthSessionStore(), clock);
        var service = new AccountService(
            repository, new AuditService(audit, clock), clock, sessions);
        var account = await service.CreateAsync(
            "tenant-a", "op@example.com", "Operator One", Strong,
            [TrexRole.Operator], Admin, "corr");
        await sessions.CreateAsync(AuthenticatedUser.Create(
            account.Id.ToString("D"), "tenant-a", [TrexRole.Operator]));

        var revoked = await service.RevokeSessionsAsync("tenant-a", account.Id, Admin, "corr-2");

        Assert.Equal(1, revoked);
        var entry = Assert.Single(audit.Entries, item => item.Action == "account.sessions.revoked");
        Assert.Contains(account.Id.ToString("D"), entry.Reason);
        Assert.Contains("1 active session", entry.Reason);
    }

    private static Harness Create()
    {
        var repository = new FakeAccountRepository();
        var audit = new CapturingAuditLog();
        var clock = new FixedClock();
        return new Harness(
            new AccountService(repository, new AuditService(audit, clock), clock),
            repository,
            audit);
    }

    private sealed record Harness(
        AccountService Service,
        FakeAccountRepository Repository,
        CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeAccountRepository : IAccountRepository
    {
        private readonly Dictionary<Guid, Account> _items = [];

        public Task<Account?> FindAsync(string tenantId, Guid accountId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue(accountId, out var account)
                && account.TenantId == tenantId ? Clone(account) : null);

        public Task<Account?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values
                .Where(account => account.NormalizedEmail == normalizedEmail)
                .Select(Clone)
                .FirstOrDefault());

        public Task<IReadOnlyList<Account>> ListAsync(string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Account>>(
                _items.Values.Where(account => account.TenantId == tenantId).Select(Clone).ToArray());

        public Task AddAsync(Account account, CancellationToken cancellationToken = default)
        {
            _items[account.Id] = Clone(account);
            return Task.CompletedTask;
        }

        public Task SaveAsync(Account account, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (!_items.TryGetValue(account.Id, out var stored) || stored.Revision != expectedRevision)
            {
                throw new AccountConcurrencyException(
                    account.Id, new InvalidOperationException("revision mismatch"));
            }

            _items[account.Id] = Clone(account);
            return Task.CompletedTask;
        }

        private static Account Clone(Account account) => Account.Rehydrate(
            account.Id, account.TenantId, account.Email, account.NormalizedEmail,
            account.DisplayName, account.Roles, account.Status, account.PasswordHash,
            account.FailedLoginCount, account.LockoutEndUtc, account.CreatedAtUtc,
            account.UpdatedAtUtc, account.Revision);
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