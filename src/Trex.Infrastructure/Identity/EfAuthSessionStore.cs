using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Domain.Identity;
using Trex.Infrastructure.Persistence;
namespace Trex.Infrastructure.Identity;

public sealed class AuthSessionRecord
{
    public string SessionHash { get; set; } = string.Empty;
    public string TenantId { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string RolesJson { get; set; } = "[]";
    public string? DisplayName { get; set; }
    public DateTimeOffset IssuedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public DateTimeOffset LastSeenAtUtc { get; set; }

    public static AuthSessionRecord FromDomain(AuthSession session) => new()
    {
        SessionHash = session.SessionHash,
        TenantId = session.TenantId,
        Subject = session.Subject,
        RolesJson = SessionClaims.SerializeRoles(session.Roles),
        DisplayName = session.DisplayName,
        IssuedAtUtc = session.IssuedAtUtc,
        ExpiresAtUtc = session.ExpiresAtUtc,
        RevokedAtUtc = session.RevokedAtUtc,
        LastSeenAtUtc = session.LastSeenAtUtc
    };

    public AuthSession ToDomain()
    {
        var roles = (JsonSerializer.Deserialize<string[]>(RolesJson) ?? [])
            .Select(role => Enum.TryParse<TrexRole>(role, ignoreCase: true, out var parsed)
                ? parsed
                : (TrexRole?)null)
            .Where(role => role is not null)
            .Select(role => role!.Value)
            .ToHashSet();
        return AuthSession.Rehydrate(
            SessionHash,
            TenantId,
            Subject,
            roles,
            DisplayName,
            IssuedAtUtc,
            ExpiresAtUtc,
            RevokedAtUtc,
            LastSeenAtUtc);
    }
}

public sealed class EfAuthSessionStore(TrexDbContext dbContext) : IAuthSessionStore
{
    public async Task AddAsync(AuthSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        dbContext.AuthSessions.Add(AuthSessionRecord.FromDomain(session));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AuthSession?> FindAsync(
        string sessionHash,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.AuthSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.SessionHash == sessionHash,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task SaveAsync(AuthSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var record = await dbContext.AuthSessions
            .FirstOrDefaultAsync(
                item => item.SessionHash == session.SessionHash,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Authentication session no longer exists.");

        record.RevokedAtUtc = session.RevokedAtUtc;
        record.LastSeenAtUtc = session.LastSeenAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<int> RevokeAllForSubjectAsync(
        string tenantId,
        string subject,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default) =>
        dbContext.AuthSessions
            .Where(session => session.TenantId == tenantId
                && session.Subject == subject
                && session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    session => session.RevokedAtUtc, revokedAtUtc.ToUniversalTime()),
                cancellationToken);

    public Task<int> PurgeAsync(
        DateTimeOffset expiredBeforeUtc,
        DateTimeOffset idleBeforeUtc,
        CancellationToken cancellationToken = default) =>
        dbContext.AuthSessions
            .Where(session => session.ExpiresAtUtc <= expiredBeforeUtc
                || session.LastSeenAtUtc <= idleBeforeUtc)
            .ExecuteDeleteAsync(cancellationToken);
}