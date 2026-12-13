namespace Trex.Domain.Identity;

/// <summary>Single-use, short-lived password reset token stored only as a hash.</summary>
public sealed record PasswordResetToken(
    Guid Id,
    string TenantId,
    Guid AccountId,
    string TokenHash,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? UsedAtUtc)
{
    public static PasswordResetToken Create(
        string tenantId,
        Guid accountId,
        string tokenHash,
        DateTimeOffset now,
        TimeSpan lifetime,
        Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromHours(24))
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        }

        return new PasswordResetToken(
            id ?? Guid.NewGuid(),
            tenantId.Trim(),
            accountId,
            tokenHash,
            now.ToUniversalTime(),
            now.ToUniversalTime().Add(lifetime),
            null);
    }

    public bool IsUsableAt(DateTimeOffset instant) =>
        UsedAtUtc is null && instant.ToUniversalTime() < ExpiresAtUtc;

    public PasswordResetToken MarkUsed(DateTimeOffset now) => this with
    {
        UsedAtUtc = now.ToUniversalTime()
    };
}