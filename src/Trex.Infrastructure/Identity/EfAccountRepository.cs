using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Domain.Identity;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Identity;

public sealed class EfAccountRepository(TrexDbContext dbContext) : IAccountRepository
{
    public async Task<Account?> FindAsync(
        string tenantId,
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        (await dbContext.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(
                account => account.TenantId == tenantId && account.Id == accountId,
                cancellationToken)
            .ConfigureAwait(false))?.ToDomain();

    public async Task<Account?> FindByEmailAsync(
        string normalizedEmail,
        CancellationToken cancellationToken = default) =>
        (await dbContext.Accounts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                account => account.NormalizedEmail == normalizedEmail,
                cancellationToken)
            .ConfigureAwait(false))?.ToDomain();

    public async Task<IReadOnlyList<Account>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.Accounts
            .AsNoTracking()
            .Where(account => account.TenantId == tenantId)
            .OrderBy(account => account.Email)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(Account account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        dbContext.Accounts.Add(AccountRecord.FromDomain(account));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        Account account,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        var record = await dbContext.Accounts
            .FirstOrDefaultAsync(
                item => item.TenantId == account.TenantId && item.Id == account.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Account no longer exists.");
        if (record.Revision != expectedRevision)
        {
            throw new AccountConcurrencyException(
                account.Id,
                new InvalidOperationException("The account revision changed."));
        }

        record.Email = account.Email;
        record.NormalizedEmail = account.NormalizedEmail;
        record.DisplayName = account.DisplayName;
        record.RolesJson = AccountRecord.FromDomain(account).RolesJson;
        record.Status = account.Status;
        record.PasswordHash = account.PasswordHash;
        record.FailedLoginCount = account.FailedLoginCount;
        record.LockoutEndUtc = account.LockoutEndUtc;
        record.UpdatedAtUtc = account.UpdatedAtUtc;
        record.Revision = account.Revision;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}