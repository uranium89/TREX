using Trex.Domain.Identity;

namespace Trex.Infrastructure.Identity;

public sealed class PasswordResetTokenRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? UsedAtUtc { get; set; }

    public static PasswordResetTokenRecord FromDomain(PasswordResetToken token) => new()
    {
        TenantId = token.TenantId,
        Id = token.Id,
        AccountId = token.AccountId,
        TokenHash = token.TokenHash,
        CreatedAtUtc = token.CreatedAtUtc,
        ExpiresAtUtc = token.ExpiresAtUtc,
        UsedAtUtc = token.UsedAtUtc
    };

    public PasswordResetToken ToDomain() => new(
        Id,
        TenantId,
        AccountId,
        TokenHash,
        CreatedAtUtc,
        ExpiresAtUtc,
        UsedAtUtc);
}