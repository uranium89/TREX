using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Trex.Application.Time;

using Trex.Domain.Identity;
namespace Trex.Application.Identity;

public sealed record AuthSession
{
    private AuthSession(
        string sessionHash,
        string tenantId,
        string subject,
        IReadOnlySet<TrexRole> roles,
        string? displayName,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? revokedAtUtc,
        DateTimeOffset lastSeenAtUtc)
    {
        SessionHash = sessionHash;
        TenantId = tenantId;
        Subject = subject;
        Roles = roles;
        DisplayName = displayName;
        IssuedAtUtc = issuedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        RevokedAtUtc = revokedAtUtc;
        LastSeenAtUtc = lastSeenAtUtc;
    }

    public string SessionHash { get; }

    public string TenantId { get; }

    public string Subject { get; }

    public IReadOnlySet<TrexRole> Roles { get; }

    public string? DisplayName { get; }

    public DateTimeOffset IssuedAtUtc { get; }

    public DateTimeOffset ExpiresAtUtc { get; }

    public DateTimeOffset? RevokedAtUtc { get; }

    public DateTimeOffset LastSeenAtUtc { get; }

    public bool IsActiveAt(DateTimeOffset instant) =>
        RevokedAtUtc is null && instant.ToUniversalTime() < ExpiresAtUtc;

    public AuthSession Revoke(DateTimeOffset revokedAtUtc) =>
        new(
            SessionHash,
            TenantId,
            Subject,
            Roles,
            DisplayName,
            IssuedAtUtc,
            ExpiresAtUtc,
            revokedAtUtc.ToUniversalTime(),
            LastSeenAtUtc);

    public AuthSession Touch(DateTimeOffset seenAtUtc) =>
        new(
            SessionHash,
            TenantId,
            Subject,
            Roles,
            DisplayName,
            IssuedAtUtc,
            ExpiresAtUtc,
            RevokedAtUtc,
            seenAtUtc.ToUniversalTime());

    public static AuthSession Create(
        string sessionHash,
        string tenantId,
        string subject,
        IEnumerable<TrexRole> roles,
        string? displayName,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        if (expiresAtUtc <= issuedAtUtc)
        {
            throw new ArgumentException("Session expiry must be after issuance.");
        }

        return new AuthSession(
            sessionHash,
            tenantId,
            subject,
            roles.Where(role => Enum.IsDefined(role)).Distinct().ToHashSet(),
            displayName,
            issuedAtUtc.ToUniversalTime(),
            expiresAtUtc.ToUniversalTime(),
            null,
            issuedAtUtc.ToUniversalTime());
    }

    public static AuthSession Rehydrate(
        string sessionHash,
        string tenantId,
        string subject,
        IReadOnlySet<TrexRole> roles,
        string? displayName,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? revokedAtUtc,
        DateTimeOffset lastSeenAtUtc) =>
        new(
            sessionHash,
            tenantId,
            subject,
            roles,
            displayName,
            issuedAtUtc.ToUniversalTime(),
            expiresAtUtc.ToUniversalTime(),
            revokedAtUtc?.ToUniversalTime(),
            lastSeenAtUtc.ToUniversalTime());
}

public sealed record SessionOptions
{
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromHours(8);

    /// <summary>A session with no activity for this long is no longer valid.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Minimum time between last-seen writes for an active session.</summary>
    public TimeSpan TouchInterval { get; init; } = TimeSpan.FromMinutes(1);

    public int TokenBytes { get; init; } = 32;

    public string CookieName { get; init; } = "trex_session";

    public SessionOptions Validate()
    {
        if (Lifetime <= TimeSpan.Zero || Lifetime > TimeSpan.FromHours(24))
        {
            throw new InvalidOperationException("Session lifetime must be between 0 and 24 hours.");
        }

        if (IdleTimeout <= TimeSpan.Zero || IdleTimeout > Lifetime)
        {
            throw new InvalidOperationException(
                "Session idle timeout must be between 0 and the session lifetime.");
        }

        if (TouchInterval < TimeSpan.Zero || TouchInterval > IdleTimeout)
        {
            throw new InvalidOperationException(
                "Session touch interval must be between 0 and the idle timeout.");
        }

        if (TokenBytes is < 16 or > 64)
        {
            throw new InvalidOperationException("Session token size must be between 16 and 64 bytes.");
        }

        return this;
    }
}

public sealed record SessionTicket(string Token, AuthSession Session);

public interface IAuthSessionStore
{
    Task AddAsync(AuthSession session, CancellationToken cancellationToken = default);

    Task<AuthSession?> FindAsync(string sessionHash, CancellationToken cancellationToken = default);

    Task SaveAsync(AuthSession session, CancellationToken cancellationToken = default);

    Task<int> RevokeAllForSubjectAsync(
        string tenantId,
        string subject,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes sessions that are expired or idle, returning the row count.</summary>
    Task<int> PurgeAsync(
        DateTimeOffset expiredBeforeUtc,
        DateTimeOffset idleBeforeUtc,
        CancellationToken cancellationToken = default);
}

public sealed class SessionService
{
    private readonly IAuthSessionStore _store;
    private readonly IClock _clock;
    private readonly SessionOptions _options;

    public SessionService(IAuthSessionStore store, IClock clock, SessionOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = (options ?? new SessionOptions()).Validate();
    }

    public async Task<SessionTicket> CreateAsync(
        AuthenticatedUser user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        var token = Base64Url(RandomNumberGenerator.GetBytes(_options.TokenBytes));
        var hash = Hash(token);
        var now = _clock.UtcNow;
        var session = AuthSession.Create(
            hash,
            user.TenantId,
            user.Subject,
            user.Roles,
            user.DisplayName,
            now,
            now.Add(_options.Lifetime));
        await _store.AddAsync(session, cancellationToken).ConfigureAwait(false);
        return new SessionTicket(token, session);
    }

    public async Task<AuthenticatedUser?> ValidateAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200)
        {
            return null;
        }

        var session = await _store.FindAsync(Hash(token), cancellationToken).ConfigureAwait(false);
        var now = _clock.UtcNow;
        if (session is null
            || !session.IsActiveAt(now)
            || now - session.LastSeenAtUtc > _options.IdleTimeout)
        {
            return null;
        }

        // Record activity without a database write on every request.
        if (now - session.LastSeenAtUtc >= _options.TouchInterval)
        {
            try
            {
                await _store.SaveAsync(session.Touch(now), cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // The session was revoked or purged concurrently; the token is no longer valid.
                return null;
            }
        }

        try
        {
            return AuthenticatedUser.Create(
                session.Subject,
                session.TenantId,
                session.Roles,
                session.DisplayName);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public async Task<bool> RevokeAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var session = await _store.FindAsync(Hash(token), cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return false;
        }

        if (session.RevokedAtUtc is null)
        {
            await _store.SaveAsync(session.Revoke(_clock.UtcNow), cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }

    public Task<int> RevokeAllAsync(
        string tenantId,
        string subject,
        CancellationToken cancellationToken = default) =>
        _store.RevokeAllForSubjectAsync(tenantId, subject, _clock.UtcNow, cancellationToken);

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>In-memory store for tests and single-process development.</summary>
public sealed class InMemoryAuthSessionStore : IAuthSessionStore
{
    private readonly Dictionary<string, AuthSession> _sessions = new(StringComparer.Ordinal);
    private readonly object _sync = new();

    public Task AddAsync(AuthSession session, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _sessions[session.SessionHash] = session;
        }

        return Task.CompletedTask;
    }

    public Task<AuthSession?> FindAsync(
        string sessionHash,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(
                _sessions.TryGetValue(sessionHash, out var session) ? session : null);
        }
    }

    public Task SaveAsync(AuthSession session, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _sessions[session.SessionHash] = session;
        }

        return Task.CompletedTask;
    }

    public Task<int> RevokeAllForSubjectAsync(
        string tenantId,
        string subject,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var revoked = 0;
            foreach (var (hash, session) in _sessions.ToArray())
            {
                if (session.TenantId == tenantId
                    && session.Subject == subject
                    && session.RevokedAtUtc is null)
                {
                    _sessions[hash] = session.Revoke(revokedAtUtc);
                    revoked++;
                }
            }

            return Task.FromResult(revoked);
        }
    }

    public Task<int> PurgeAsync(
        DateTimeOffset expiredBeforeUtc,
        DateTimeOffset idleBeforeUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var purged = 0;
            foreach (var (hash, session) in _sessions.ToArray())
            {
                if (session.ExpiresAtUtc <= expiredBeforeUtc
                    || session.LastSeenAtUtc <= idleBeforeUtc)
                {
                    _sessions.Remove(hash);
                    purged++;
                }
            }

            return Task.FromResult(purged);
        }
    }
}

public static class SessionClaims
{
    public const string Tenant = "trex_tenant";
    public const string Roles = "roles";

    public static string SerializeRoles(IEnumerable<TrexRole> roles) =>
        JsonSerializer.Serialize(roles.Select(role => role.ToString()).ToArray());
}