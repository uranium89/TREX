using Trex.Domain.Identity;

namespace Trex.Application.Identity;

public interface IPasswordResetTokenRepository
{
    Task AddAsync(PasswordResetToken token, CancellationToken cancellationToken = default);

    Task<PasswordResetToken?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default);

    Task SaveAsync(PasswordResetToken token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks one unused token used with a single conditional update. Returns false when the
    /// token was already used (for example a concurrent redemption won the race).
    /// </summary>
    Task<bool> TryConsumeAsync(
        string tenantId,
        Guid tokenId,
        DateTimeOffset usedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>Voids every outstanding token for an account, returning the row count.</summary>
    Task<int> VoidOutstandingAsync(
        string tenantId,
        Guid accountId,
        DateTimeOffset usedAtUtc,
        CancellationToken cancellationToken = default);
}