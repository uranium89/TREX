using System.Text;
using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Security;

public sealed record SecretEntry(
    string TenantId,
    string Name,
    string EnvelopeJson,
    DateTimeOffset UpdatedAtUtc);

public interface ISecretRepository
{
    Task<SecretEntry?> FindAsync(
        string tenantId,
        string name,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SecretEntry>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(SecretEntry entry, CancellationToken cancellationToken = default);

    Task SaveAsync(SecretEntry entry, CancellationToken cancellationToken = default);

    Task DeleteAsync(string tenantId, string name, CancellationToken cancellationToken = default);
}

public sealed class SecretNotFoundException(string name)
    : Exception($"Secret '{name}' does not exist.");

/// <summary>
/// Tenant-scoped secret store encrypted with envelope encryption. Reads/writes require the
/// ManageIntegrations capability, cross-tenant access is denied, and every access is audited
/// without logging values. Rotation re-encrypts with the active KMS key without exporting
/// plaintext.
/// </summary>
public sealed class SecretService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ISecretRepository _repository;
    private readonly IEnvelopeEncryptionService _encryption;
    private readonly IAuthorizationService _authorization;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public SecretService(
        ISecretRepository repository,
        IEnvelopeEncryptionService encryption,
        IAuthorizationService authorization,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _encryption = encryption ?? throw new ArgumentNullException(nameof(encryption));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task PutAsync(
        AuthenticatedUser user,
        string tenantId,
        string name,
        string value,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        ValidateName(name);
        ArgumentNullException.ThrowIfNull(value);

        var envelope = await _encryption
            .EncryptAsync(Encoding.UTF8.GetBytes(value), Aad(tenantId, name), cancellationToken)
            .ConfigureAwait(false);
        var entry = new SecretEntry(
            tenantId.Trim(),
            name.Trim(),
            JsonSerializer.Serialize(envelope, JsonOptions),
            _clock.UtcNow);
        var existing = await _repository.FindAsync(tenantId, name, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            await _repository.AddAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _repository.SaveAsync(entry, cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(
            tenantId, user, "secret.written", $"Secret '{entry.Name}' written.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> GetAsync(
        AuthenticatedUser user,
        string tenantId,
        string name,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        ValidateName(name);

        var entry = await _repository.FindAsync(tenantId, name, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SecretNotFoundException(name);
        try
        {
            var envelope = JsonSerializer.Deserialize<EnvelopeCiphertext>(
                entry.EnvelopeJson, JsonOptions)
                ?? throw new EnvelopeEncryptionException("The secret envelope is empty.");
            var plaintext = await _encryption
                .DecryptAsync(envelope, Aad(tenantId, name), cancellationToken)
                .ConfigureAwait(false);
            await AuditAsync(
                tenantId, user, "secret.read", $"Secret '{entry.Name}' read.",
                correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (Exception exception) when (exception is EnvelopeEncryptionException or JsonException)
        {
            await AuditAsync(
                tenantId, user, "secret.read.failed",
                $"Secret '{entry.Name}' could not be decrypted.",
                correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<string>> ListAsync(
        AuthenticatedUser user,
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        var entries = await _repository.ListAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return entries.Select(entry => entry.Name).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Re-encrypts with the active KMS key; plaintext never leaves this service.</summary>
    public async Task RotateAsync(
        AuthenticatedUser user,
        string tenantId,
        string name,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        ValidateName(name);
        var entry = await _repository.FindAsync(tenantId, name, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SecretNotFoundException(name);
        var envelope = JsonSerializer.Deserialize<EnvelopeCiphertext>(
            entry.EnvelopeJson, JsonOptions)
            ?? throw new EnvelopeEncryptionException("The secret envelope is empty.");
        var plaintext = await _encryption
            .DecryptAsync(envelope, Aad(tenantId, name), cancellationToken)
            .ConfigureAwait(false);
        var rotated = await _encryption
            .EncryptAsync(plaintext, Aad(tenantId, name), cancellationToken)
            .ConfigureAwait(false);
        await _repository.SaveAsync(
            entry with
            {
                EnvelopeJson = JsonSerializer.Serialize(rotated, JsonOptions),
                UpdatedAtUtc = _clock.UtcNow
            },
            cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId, user, "secret.rotated", $"Secret '{entry.Name}' re-wrapped.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(
        AuthenticatedUser user,
        string tenantId,
        string name,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        Authorize(user, tenantId);
        ValidateName(name);
        await _repository.DeleteAsync(tenantId, name, cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId, user, "secret.deleted", $"Secret '{name}' deleted.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
    }

    private void Authorize(AuthenticatedUser user, string tenantId)
    {
        ArgumentNullException.ThrowIfNull(user);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ManageIntegrations);
        TenantGuard.Ensure(_tenant, tenantId);
    }

    private static void ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Trim().Length > 200
            || name.Any(character => !char.IsAsciiLetterOrDigit(character)
                && character is not '-' and not '_' and not '.'))
        {
            throw new ArgumentException("Secret names are limited to [A-Za-z0-9._-].", nameof(name));
        }
    }

    private static string Aad(string tenantId, string name) => $"{tenantId.Trim()}|{name.Trim()}";

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        AuthenticatedUser user,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = user.Subject,
                ActorCategory = AuditActorCategory.Human,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}