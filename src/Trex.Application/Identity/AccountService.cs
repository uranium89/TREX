using System.Security.Cryptography;
using System.Text;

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
    IClock clock,
    SessionService? sessions = null,
    IPasswordResetTokenRepository? resetTokens = null)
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
            try
            {
                var failed = await SaveWithRetryAsync(
                    account.TenantId,
                    account.Id,
                    item =>
                    {
                        // An expired lock must not re-lock the account after a single try.
                        item.ClearExpiredLock(now);
                        return item.RecordFailedLogin(MaxFailures, LockoutDuration, now);
                    },
                    cancellationToken).ConfigureAwait(false);
                await AuditLoginAsync(
                    failed, "auth.login.failed", AuditOutcome.Denied,
                    "Password verification failed.", cancellationToken).ConfigureAwait(false);
            }
            catch (AccountConcurrencyException)
            {
                // Concurrent failures exhausted the retries; the attempt still failed and
                // must not surface as a 500.
            }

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
            await AuditAccountAsync(
                account,
                actor,
                "account.password.change.denied",
                "Current password verification failed.",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw new InvalidCredentialsException();
        }

        EnsurePolicy(newPassword, account.Email, account.DisplayName);
        var now = clock.UtcNow;
        var updated = await SaveWithRetryAsync(
            tenantId,
            accountId,
            item => item.WithPasswordHash(PasswordHasher.Hash(newPassword), now),
            cancellationToken).ConfigureAwait(false);
        await RevokeSessionsAsync(updated, cancellationToken).ConfigureAwait(false);
        if (resetTokens is not null)
        {
            await resetTokens.VoidOutstandingAsync(tenantId, accountId, now, cancellationToken)
                .ConfigureAwait(false);
        }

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

    public async Task<Account> DisableAsync(
        string tenantId,
        Guid accountId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var account = await LoadAsync(tenantId, accountId, cancellationToken).ConfigureAwait(false);
        await EnsureAdminRemainsAsync(tenantId, account, remainsAdmin: false, cancellationToken)
            .ConfigureAwait(false);
        var now = clock.UtcNow;
        var disabled = await SaveWithRetryAsync(
            tenantId, accountId, item => item.Disable(now), cancellationToken).ConfigureAwait(false);
        await RevokeSessionsAsync(disabled, cancellationToken).ConfigureAwait(false);
        await AuditAccountAsync(
            disabled, actor, "account.disabled", "Account disabled; sessions revoked.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return disabled;
    }

    public async Task<Account> EnableAsync(
        string tenantId,
        Guid accountId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var enabled = await SaveWithRetryAsync(
            tenantId, accountId, item => item.Enable(now), cancellationToken).ConfigureAwait(false);
        await AuditAccountAsync(
            enabled, actor, "account.enabled", "Account enabled.", correlationId,
            AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return enabled;
    }

    public async Task<Account> UnlockAsync(
        string tenantId,
        Guid accountId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var unlocked = await SaveWithRetryAsync(
            tenantId, accountId, item => item.Unlock(now), cancellationToken).ConfigureAwait(false);
        await AuditAccountAsync(
            unlocked, actor, "account.unlocked", "Account lockout cleared by an administrator.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return unlocked;
    }

    public async Task<Account> SetRolesAsync(
        string tenantId,
        Guid accountId,
        IReadOnlySet<TrexRole> roles,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var account = await LoadAsync(tenantId, accountId, cancellationToken).ConfigureAwait(false);
        var remainsAdmin = roles.Contains(TrexRole.Admin);
        await EnsureAdminRemainsAsync(tenantId, account, remainsAdmin, cancellationToken)
            .ConfigureAwait(false);
        var now = clock.UtcNow;
        var updated = await SaveWithRetryAsync(
            tenantId,
            accountId,
            item => item.ChangeRoles(roles, now),
            cancellationToken).ConfigureAwait(false);
        await RevokeSessionsAsync(updated, cancellationToken).ConfigureAwait(false);
        await AuditAccountAsync(
            updated,
            actor,
            "account.roles.changed",
            $"Roles set to {string.Join(',', updated.Roles)}; sessions revoked.",
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<(string Token, DateTimeOffset ExpiresAtUtc)> IssuePasswordResetAsync(
        string tenantId,
        Guid accountId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        if (resetTokens is null)
        {
            throw new InvalidOperationException("Password reset storage is not configured.");
        }

        var account = await LoadAsync(tenantId, accountId, cancellationToken).ConfigureAwait(false);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var now = clock.UtcNow;
        // Only the newest token may be redeemed.
        await resetTokens.VoidOutstandingAsync(tenantId, accountId, now, cancellationToken)
            .ConfigureAwait(false);
        var record = PasswordResetToken.Create(
            tenantId,
            accountId,
            HashToken(token),
            now,
            TimeSpan.FromMinutes(30));
        await resetTokens.AddAsync(record, cancellationToken).ConfigureAwait(false);
        await AuditAccountAsync(
            account,
            actor,
            "account.password.reset.issued",
            $"One-time reset token issued until {record.ExpiresAtUtc:O}.",
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);
        return (token, record.ExpiresAtUtc);
    }

    public async Task ResetPasswordAsync(
        string token,
        string newPassword,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        if (resetTokens is null)
        {
            throw new InvalidOperationException("Password reset storage is not configured.");
        }

        var now = clock.UtcNow;
        var record = await resetTokens.FindByHashAsync(HashToken(token), cancellationToken)
            .ConfigureAwait(false);
        if (record is null || !record.IsUsableAt(now))
        {
            throw new InvalidResetTokenException();
        }

        var tenantId = record.TenantId;
        var account = await LoadAsync(tenantId, record.AccountId, cancellationToken)
            .ConfigureAwait(false);
        EnsurePolicy(newPassword, account.Email, account.DisplayName);

        // Consume the token with one conditional update: a concurrent redemption loses here
        // instead of overwriting the winner's password.
        if (!await resetTokens.TryConsumeAsync(tenantId, record.Id, now, cancellationToken)
                .ConfigureAwait(false))
        {
            throw new InvalidResetTokenException();
        }

        var updated = await SaveWithRetryAsync(
            tenantId,
            account.Id,
            item => item.WithPasswordHash(PasswordHasher.Hash(newPassword), now),
            cancellationToken).ConfigureAwait(false);
        await resetTokens.VoidOutstandingAsync(tenantId, account.Id, now, cancellationToken)
            .ConfigureAwait(false);
        await RevokeSessionsAsync(updated, cancellationToken).ConfigureAwait(false);
        await AuditAccountAsync(
            updated,
            actor,
            "account.password.reset.completed",
            "Password reset completed; reset token consumed; sessions revoked.",
            correlationId,
            AuditOutcome.Allowed,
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
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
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
            catch (AccountConcurrencyException) when (attempt < maxAttempts)
            {
                // Another writer won; reload and retry so concurrent failures are all counted.
                await Task.Delay(TimeSpan.FromMilliseconds(5 * attempt), cancellationToken)
                    .ConfigureAwait(false);
            }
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

    private async Task<Account> LoadAsync(
        string tenantId,
        Guid accountId,
        CancellationToken cancellationToken) =>
        await repository.FindAsync(tenantId, accountId, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidCredentialsException();

    private async Task EnsureAdminRemainsAsync(
        string tenantId,
        Account account,
        bool remainsAdmin,
        CancellationToken cancellationToken)
    {
        if (!account.Roles.Contains(TrexRole.Admin) || remainsAdmin)
        {
            return;
        }

        var others = await repository.ListAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (!others.Any(candidate =>
                candidate.Id != account.Id
                && candidate.Status == AccountStatus.Active
                && candidate.Roles.Contains(TrexRole.Admin)))
        {
            throw new LastAdminException();
        }
    }

    public async Task<int> RevokeSessionsAsync(
        string tenantId,
        Guid accountId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var account = await LoadAsync(tenantId, accountId, cancellationToken).ConfigureAwait(false);
        var revoked = 0;
        if (sessions is not null)
        {
            revoked = await sessions
                .RevokeAllAsync(account.TenantId, account.Id.ToString("D"), cancellationToken)
                .ConfigureAwait(false);
        }

        await AuditAccountAsync(
            account, actor, "account.sessions.revoked",
            $"{revoked} active session(s) revoked by an administrator.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return revoked;
    }

    private async Task RevokeSessionsAsync(Account account, CancellationToken cancellationToken)
    {
        if (sessions is not null)
        {
            await sessions.RevokeAllAsync(
                account.TenantId, account.Id.ToString("D"), cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<AuditEntry> AuditAccountAsync(
        Account account,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = account.TenantId,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = $"Account {account.Id:D}: {reason}"
            },
            cancellationToken);

    private static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static void EnsurePolicy(string password, string email, string displayName)
    {
        var result = PasswordPolicy.Validate(password, email, displayName);
        if (!result.IsValid)
        {
            throw new PasswordPolicyException(result.Errors);
        }
    }
}