using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Domain.Identity;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Identity;

public sealed class EfPasswordResetTokenRepository(TrexDbContext dbContext)
    : IPasswordResetTokenRepository
{
    public async Task AddAsync(
        PasswordResetToken token,
        CancellationToken cancellationToken = default)
    {
        dbContext.PasswordResetTokens.Add(PasswordResetTokenRecord.FromDomain(token));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<PasswordResetToken?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default) =>
        (await dbContext.PasswordResetTokens
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                token => token.TokenHash == tokenHash,
                cancellationToken)
            .ConfigureAwait(false))?.ToDomain();

    public async Task SaveAsync(
        PasswordResetToken token,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.PasswordResetTokens
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                item => item.TenantId == token.TenantId && item.Id == token.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Reset token no longer exists.");
        record.UsedAtUtc = token.UsedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}