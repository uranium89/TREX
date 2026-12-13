using Trex.Domain.Identity;

namespace Trex.Application.Identity;

public sealed record AccountListItem(
    Guid Id,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    string Status,
    int FailedLoginCount,
    DateTimeOffset? LockoutEndUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateAccountRequest(
    string Email,
    string DisplayName,
    string Password,
    IReadOnlyList<TrexRole> Roles);

public sealed record UpdateAccountRolesRequest(IReadOnlyList<TrexRole> Roles);

public sealed record IssuedResetTokenView(
    Guid AccountId,
    string Token,
    DateTimeOffset ExpiresAtUtc);

public static class AccountAdminMapper
{
    public static AccountListItem ToView(Account account) => new(
        account.Id,
        account.Email,
        account.DisplayName,
        account.Roles.Select(role => role.ToString()).ToArray(),
        account.Status.ToString(),
        account.FailedLoginCount,
        account.LockoutEndUtc,
        account.CreatedAtUtc);
}