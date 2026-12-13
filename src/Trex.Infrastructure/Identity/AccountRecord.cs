using System.Text.Json;

using Trex.Domain.Identity;

namespace Trex.Infrastructure.Identity;

public sealed class AccountRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string RolesJson { get; set; } = "[]";
    public AccountStatus Status { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEndUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long Revision { get; set; }

    public static AccountRecord FromDomain(Account account) => new()
    {
        TenantId = account.TenantId,
        Id = account.Id,
        Email = account.Email,
        NormalizedEmail = account.NormalizedEmail,
        DisplayName = account.DisplayName,
        RolesJson = JsonSerializer.Serialize(account.Roles.Select(role => role.ToString())),
        Status = account.Status,
        PasswordHash = account.PasswordHash,
        FailedLoginCount = account.FailedLoginCount,
        LockoutEndUtc = account.LockoutEndUtc,
        CreatedAtUtc = account.CreatedAtUtc,
        UpdatedAtUtc = account.UpdatedAtUtc,
        Revision = account.Revision
    };

    public Account ToDomain()
    {
        var roles = (JsonSerializer.Deserialize<string[]>(RolesJson) ?? [])
            .Select(role => Enum.TryParse<TrexRole>(role, ignoreCase: true, out var parsed)
                ? parsed
                : (TrexRole?)null)
            .Where(role => role is not null)
            .Select(role => role!.Value)
            .ToHashSet();
        return Account.Rehydrate(
            Id,
            TenantId,
            Email,
            NormalizedEmail,
            DisplayName,
            roles,
            Status,
            PasswordHash,
            FailedLoginCount,
            LockoutEndUtc,
            CreatedAtUtc,
            UpdatedAtUtc,
            Revision);
    }
}