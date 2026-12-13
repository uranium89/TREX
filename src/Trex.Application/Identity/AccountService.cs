using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Identity;

namespace Trex.Application.Identity;

/// <summary>
/// Sole authority for password verification. All create/change/reset paths enforce policy and
/// append audit records; password values are never logged.
/// </summary>
public sealed class AccountService(
    IAccountRepository repository,
    AuditService audit,
    IClock clock)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly Lazy<string> DummyHash =
        new(() => PasswordHasher.Hash("not-a-real-password-timing-pad"));

    public async Task<Account> CreateAsync(
        string tenantId,
        string email,
        string displayName,
        string password,
        IEnumerable<TrexRole> roles,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        var normalized = Account.NormalizeEmail(email);
        if (await repository.FindByEmailAsync(normalized, cancellationToken).ConfigureAwait(false)
            is not null)
        {
            throw new AccountAlreadyExistsException();
        }

        EnsurePolicy(password, email, displayName);
        var now = clock.UtcNow;
        var account = Account.Create(
            tenantId,
            email,
            displayName,
            roles,
            PasswordHasher.Hash(password),
            now);
        await repository.AddAsync(account, cancellationToken).ConfigureAwait(false);
        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "account.created",
                OccurredAtUtc = now,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = $"Account {account.Id:D} created with roles "
                    + $"{string.Join(',', account.Roles)}."
            },
            cancellationToken).ConfigureAwait(false);
        return account;
    }

    public async Task<Account> VerifyCredentialsAsync(
        string email,
        string password,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var normalized = Account.NormalizeEmail(email);
        var account = await repository.FindByEmailAsync(normalized, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            _ = PasswordHasher.Verify(password, DummyHash.Value);
            throw new InvalidCredentialsException();
        }

        if (account.IsLockedAt(now))
        {
            _ = PasswordHasher.Verify(password, DummyHash.Value);
            throw new InvalidCredentialsException();
        }

        if (account.Status == AccountStatus.Disabled)
        {
            _ = PasswordHasher.Verify(password, account.PasswordHash);
            throw new InvalidCredentialsException();
        }

        var verification = PasswordHasher.Verify(password, account.PasswordHash);
        if (verification == PasswordVerificationResult.Failed)
        {
            var failed = await SaveWithRetryAsync(
                account.TenantId,
                account.Id,
                item => item.RecordFailedLogin(MaxFailures, LockoutDuration, now),
                cancellationToken).ConfigureAwait(false);
            await AuditLoginAsync(
                failed, "auth.login.failed", AuditOutcome.Denied,
                "Password verification failed.", cancellationToken).ConfigureAwait(false);
            throw new InvalidCredentialsException();
        }

        var authenticated = await SaveWithRetryAsync(
            account.TenantId,
            account.Id,
            item =>
            {
                item.ClearExpiredLock(now);
                item.ResetFailures(now);
                if (verification == PasswordVerificationResult.SuccessRehashNeeded)
                {
                    item.WithPasswordHash(PasswordHasher.Hash(password), now);
                }

                return item;
            },
            cancellationToken).ConfigureAwait(false);
        await AuditLoginAsync(
            authenticated, "auth.login.succeeded", AuditOutcome.Allowed,
            "Account password verified.", cancellationToken).ConfigureAwait(false);
        return authenticated;
    }

    public async Task ChangePasswordAsync(
        string tenantId,
        Guid accountId,
        string currentPassword,
        string newPassword,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var account = await repository.FindAsync(tenantId, accountId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidCredentialsException();
        if (PasswordHasher.Verify(currentPassword, account.PasswordHash)
            == PasswordVerificationResult.Failed)
        {
            throw new InvalidCredentialsException();
        }

        EnsurePolicy(newPassword, account.Email, account.DisplayName);
        var now = clock.UtcNow;
        await SaveWithRetryAsync(
            tenantId,
            accountId,
            item => item.WithPasswordHash(PasswordHasher.Hash(newPassword), now),
            cancellationToken).ConfigureAwait(false);
        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "account.password.changed",
                OccurredAtUtc = now,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = $"Password changed for account {accountId:D}; no password material retained."
            },
            cancellationToken).ConfigureAwait(false);
    }

    public Task<Account?> FindAsync(
        string tenantId,
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        repository.FindAsync(tenantId, accountId, cancellationToken);

    public Task<IReadOnlyList<Account>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        repository.ListAsync(tenantId, cancellationToken);

    private async Task<Account> SaveWithRetryAsync(
        string tenantId,
        Guid accountId,
        Func<Account, Account> change,
        CancellationToken cancellationToken)
    {
        var account = await repository.FindAsync(tenantId, accountId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidCredentialsException();
        var expected = account.Revision;
        change(account);
        try
        {
            await repository.SaveAsync(account, expected, cancellationToken).ConfigureAwait(false);
            return account;
        }
        catch (AccountConcurrencyException)
        {
            var retry = await repository.FindAsync(tenantId, accountId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidCredentialsException();
            expected = retry.Revision;
            change(retry);
            await repository.SaveAsync(retry, expected, cancellationToken).ConfigureAwait(false);
            return retry;
        }
    }

    private Task<AuditEntry> AuditLoginAsync(
        Account account,
        string action,
        AuditOutcome outcome,
        string reason,
        CancellationToken cancellationToken) =>
        audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = account.TenantId,
                ActorId = account.Id.ToString("D"),
                ActorCategory = AuditActorCategory.Human,
                Action = action,
                OccurredAtUtc = clock.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);

    private static void EnsurePolicy(string password, string email, string displayName)
    {
        var result = PasswordPolicy.Validate(password, email, displayName);
        if (!result.IsValid)
        {
            throw new PasswordPolicyException(result.Errors);
        }
    }
}