using Trex.Domain.Identity;

namespace Trex.Application.Identity;

public interface IPasswordResetTokenRepository
{
    Task AddAsync(PasswordResetToken token, CancellationToken cancellationToken = default);

    Task<PasswordResetToken?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default);

    Task SaveAsync(PasswordResetToken token, CancellationToken cancellationToken = default);
}