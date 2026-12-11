using System.Security.Cryptography;

namespace Trex.Application.Security;

public sealed record WrappedKey(string KeyId, string Algorithm, byte[] Ciphertext);

public interface IKeyWrappingProvider
{
    string ActiveKeyId { get; }

    Task<WrappedKey> WrapAsync(
        ReadOnlyMemory<byte> dataKey,
        string associatedData,
        CancellationToken cancellationToken = default);

    Task<byte[]> UnwrapAsync(
        WrappedKey wrappedKey,
        string associatedData,
        CancellationToken cancellationToken = default);
}

public sealed record EnvelopeCiphertext(
    string KeyId,
    string WrappingAlgorithm,
    byte[] WrappedKey,
    byte[] Nonce,
    byte[] Tag,
    byte[] Ciphertext,
    string PayloadAlgorithm = "AES-256-GCM");

public interface IEnvelopeEncryptionService
{
    Task<EnvelopeCiphertext> EncryptAsync(
        ReadOnlyMemory<byte> plaintext,
        string associatedData,
        CancellationToken cancellationToken = default);

    Task<byte[]> DecryptAsync(
        EnvelopeCiphertext envelope,
        string associatedData,
        CancellationToken cancellationToken = default);
}

public sealed class EnvelopeEncryptionException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Envelope encryption: a random data key protects the payload with AES-256-GCM, and the
/// configured KMS/key-wrapping provider protects the data key. Rotation changes the wrapping
/// key without exposing plaintext outside the service.
/// </summary>
public sealed class EnvelopeEncryptionService(IKeyWrappingProvider wrappingProvider)
    : IEnvelopeEncryptionService
{
    private const int DataKeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    public async Task<EnvelopeCiphertext> EncryptAsync(
        ReadOnlyMemory<byte> plaintext,
        string associatedData,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(associatedData);

        var dataKey = RandomNumberGenerator.GetBytes(DataKeyBytes);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var tag = new byte[TagBytes];
            var ciphertext = new byte[plaintext.Length];
            using var aes = new AesGcm(dataKey, TagBytes);
            aes.Encrypt(nonce, plaintext.Span, ciphertext, tag, System.Text.Encoding.UTF8.GetBytes(associatedData));

            var wrapped = await wrappingProvider
                .WrapAsync(dataKey, associatedData, cancellationToken)
                .ConfigureAwait(false);
            return new EnvelopeCiphertext(
                wrapped.KeyId,
                wrapped.Algorithm,
                wrapped.Ciphertext,
                nonce,
                tag,
                ciphertext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public async Task<byte[]> DecryptAsync(
        EnvelopeCiphertext envelope,
        string associatedData,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentException.ThrowIfNullOrWhiteSpace(associatedData);

        var dataKey = await wrappingProvider
            .UnwrapAsync(
                new WrappedKey(envelope.KeyId, envelope.WrappingAlgorithm, envelope.WrappedKey),
                associatedData,
                cancellationToken)
            .ConfigureAwait(false);
        try
        {
            var plaintext = new byte[envelope.Ciphertext.Length];
            using var aes = new AesGcm(dataKey, TagBytes);
            try
            {
                aes.Decrypt(
                    envelope.Nonce,
                    envelope.Ciphertext,
                    envelope.Tag,
                    plaintext,
                    System.Text.Encoding.UTF8.GetBytes(associatedData));
            }
            catch (CryptographicException exception)
            {
                throw new EnvelopeEncryptionException(
                    "Envelope content failed integrity verification.", exception);
            }

            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }
}

/// <summary>
/// Local development/test KEK provider. Multiple keys are supported so historical envelopes
/// remain decryptable after rotation; the active key is used for new wraps.
/// </summary>
public sealed class AesKekWrappingKeyProvider : IKeyWrappingProvider
{
    private const byte Version = 1;
    private readonly Dictionary<string, byte[]> _keys;
    private readonly string _activeKeyId;

    public AesKekWrappingKeyProvider(IReadOnlyDictionary<string, string> base64Keys, string activeKeyId)
    {
        ArgumentNullException.ThrowIfNull(base64Keys);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyId);
        _keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (keyId, value) in base64Keys)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
            byte[] key;
            try
            {
                key = Convert.FromBase64String(value);
            }
            catch (FormatException exception)
            {
                throw new EnvelopeEncryptionException(
                    $"Wrapping key '{keyId}' is not valid base64.", exception);
            }

            if (key.Length != 32)
            {
                throw new EnvelopeEncryptionException(
                    $"Wrapping key '{keyId}' must be 32 bytes.");
            }

            _keys[keyId] = key;
        }

        if (!_keys.ContainsKey(activeKeyId))
        {
            throw new EnvelopeEncryptionException("The active wrapping key is not configured.");
        }

        _activeKeyId = activeKeyId;
    }

    public string ActiveKeyId => _activeKeyId;

    public Task<WrappedKey> WrapAsync(
        ReadOnlyMemory<byte> dataKey,
        string associatedData,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var kek = _keys[_activeKeyId];
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var ciphertext = new byte[dataKey.Length];
        using var aes = new AesGcm(kek, 16);
        aes.Encrypt(
            nonce,
            dataKey.Span,
            ciphertext,
            tag,
            System.Text.Encoding.UTF8.GetBytes(associatedData));

        var payload = new byte[1 + 12 + 16 + ciphertext.Length];
        payload[0] = Version;
        nonce.CopyTo(payload, 1);
        tag.CopyTo(payload, 13);
        ciphertext.CopyTo(payload, 29);
        return Task.FromResult(new WrappedKey(_activeKeyId, "AES-256-GCM-KEK", payload));
    }

    public Task<byte[]> UnwrapAsync(
        WrappedKey wrappedKey,
        string associatedData,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        ArgumentNullException.ThrowIfNull(wrappedKey);
        if (!_keys.TryGetValue(wrappedKey.KeyId, out var kek))
        {
            throw new EnvelopeEncryptionException(
                "The wrapping key for this envelope is unavailable.");
        }

        if (wrappedKey.Ciphertext.Length < 29 || wrappedKey.Ciphertext[0] != Version)
        {
            throw new EnvelopeEncryptionException("The wrapped key format is not supported.");
        }

        var nonce = wrappedKey.Ciphertext.AsSpan(1, 12);
        var tag = wrappedKey.Ciphertext.AsSpan(13, 16);
        var ciphertext = wrappedKey.Ciphertext.AsSpan(29);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(kek, 16);
            aes.Decrypt(
                nonce,
                ciphertext,
                tag,
                plaintext,
                System.Text.Encoding.UTF8.GetBytes(associatedData));
            return Task.FromResult(plaintext);
        }
        catch (CryptographicException exception)
        {
            throw new EnvelopeEncryptionException(
                "The wrapped key failed integrity verification.", exception);
        }
    }
}