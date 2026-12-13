namespace Trex.Domain.Identity;

/// <summary>
/// Tenant-scoped local account. Stores only an opaque, versioned password hash; plaintext
/// passwords never enter the domain. Normalized email is globally unique across tenants.
/// </summary>
public sealed class Account
{
    private Account(
        Guid id,
        string tenantId,
        string email,
        string normalizedEmail,
        string displayName,
        IReadOnlySet<TrexRole> roles,
        AccountStatus status,
        string passwordHash,
        int failedLoginCount,
        DateTimeOffset? lockoutEndUtc,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        long revision)
    {
        Id = id;
        TenantId = tenantId;
        Email = email;
        NormalizedEmail = normalizedEmail;
        DisplayName = displayName;
        Roles = roles;
        Status = status;
        PasswordHash = passwordHash;
        FailedLoginCount = failedLoginCount;
        LockoutEndUtc = lockoutEndUtc;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Revision = revision;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public string Email { get; }

    public string NormalizedEmail { get; }

    public string DisplayName { get; }

    public IReadOnlySet<TrexRole> Roles { get; private set; }

    public AccountStatus Status { get; private set; }

    public string PasswordHash { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutEndUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public long Revision { get; private set; }

    public bool IsActive => Status == AccountStatus.Active;

    public bool IsLockedAt(DateTimeOffset instant) =>
        Status == AccountStatus.Locked
        && (LockoutEndUtc is null || LockoutEndUtc > instant);

    public static Account Create(
        string tenantId,
        string email,
        string displayName,
        IEnumerable<TrexRole> roles,
        string passwordHash,
        DateTimeOffset now,
        Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        var trimmedEmail = email.Trim();
        if (trimmedEmail.Length > 320 || displayName.Trim().Length > 200 || tenantId.Trim().Length > 64)
        {
            throw new ArgumentException("Account email, display name, or tenant is too long.");
        }

        var distinctRoles = roles.Where(role => Enum.IsDefined(role)).Distinct().ToHashSet();
        if (distinctRoles.Count == 0)
        {
            throw new ArgumentException("An account requires at least one known role.", nameof(roles));
        }

        return new Account(
            id ?? Guid.NewGuid(),
            tenantId.Trim(),
            trimmedEmail,
            NormalizeEmail(trimmedEmail),
            displayName.Trim(),
            distinctRoles,
            AccountStatus.Active,
            passwordHash,
            0,
            null,
            now.ToUniversalTime(),
            now.ToUniversalTime(),
            0);
    }

    public static Account Rehydrate(
        Guid id,
        string tenantId,
        string email,
        string normalizedEmail,
        string displayName,
        IReadOnlySet<TrexRole> roles,
        AccountStatus status,
        string passwordHash,
        int failedLoginCount,
        DateTimeOffset? lockoutEndUtc,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        long revision) =>
        new(
            id,
            tenantId,
            email,
            normalizedEmail,
            displayName,
            roles,
            status,
            passwordHash,
            failedLoginCount,
            lockoutEndUtc?.ToUniversalTime(),
            createdAtUtc.ToUniversalTime(),
            updatedAtUtc.ToUniversalTime(),
            revision);

    public static string NormalizeEmail(string email) =>
        email.Trim().ToLowerInvariant();

    public Account WithPasswordHash(string passwordHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        if (Status == AccountStatus.Locked)
        {
            Status = AccountStatus.Active;
        }

        Touch(now);
        return this;
    }

    public Account RecordFailedLogin(int maxFailures, TimeSpan lockout, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFailures, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lockout, TimeSpan.Zero);

        FailedLoginCount++;
        if (FailedLoginCount >= maxFailures)
        {
            Status = AccountStatus.Locked;
            LockoutEndUtc = now.ToUniversalTime().Add(lockout);
        }

        Touch(now);
        return this;
    }

    public Account ResetFailures(DateTimeOffset now)
    {
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        if (Status == AccountStatus.Locked)
        {
            Status = AccountStatus.Active;
        }

        Touch(now);
        return this;
    }

    public Account ClearExpiredLock(DateTimeOffset now)
    {
        if (Status == AccountStatus.Locked
            && LockoutEndUtc is { } end
            && end <= now.ToUniversalTime())
        {
            Status = AccountStatus.Active;
            FailedLoginCount = 0;
            LockoutEndUtc = null;
            Touch(now);
        }

        return this;
    }

    public Account Disable(DateTimeOffset now)
    {
        Status = AccountStatus.Disabled;
        Touch(now);
        return this;
    }

    public Account Enable(DateTimeOffset now)
    {
        Status = AccountStatus.Active;
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        Touch(now);
        return this;
    }

    public Account Unlock(DateTimeOffset now)
    {
        if (Status == AccountStatus.Locked)
        {
            Status = AccountStatus.Active;
        }

        FailedLoginCount = 0;
        LockoutEndUtc = null;
        Touch(now);
        return this;
    }

    public Account ChangeRoles(IEnumerable<TrexRole> roles, DateTimeOffset now)
    {
        var distinct = roles.Where(role => Enum.IsDefined(role)).Distinct().ToHashSet();
        if (distinct.Count == 0)
        {
            throw new ArgumentException("An account requires at least one known role.", nameof(roles));
        }

        Roles = distinct;
        Touch(now);
        return this;
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAtUtc = now.ToUniversalTime();
        Revision++;
    }
}

public sealed class AccountConcurrencyException(Guid accountId, Exception innerException)
    : Exception($"Account '{accountId}' was modified concurrently.", innerException)
{
    public Guid AccountId { get; } = accountId;
}