using Trex.Domain.Identity;

namespace Trex.Application.Identity;

public interface IAccountRepository
{
    Task<Account?> FindAsync(
        string tenantId,
        Guid accountId,
        CancellationToken cancellationToken = default);

    Task<Account?> FindByEmailAsync(
        string normalizedEmail,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Account>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(Account account, CancellationToken cancellationToken = default);

    Task SaveAsync(
        Account account,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}