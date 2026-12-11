using System.Security.Cryptography;
using System.Text;

using Trex.Application.Evidence;
using Trex.Infrastructure.Observability;

namespace Trex.Infrastructure.Evidence;

public sealed record EvidenceEncryptionOptions
{
    public string KeyId { get; init; } = "local-v1";

    /// <summary>Base64-encoded 32-byte AES-256 key. Never commit a real key.</summary>
    public string Base64Key { get; init; } = string.Empty;
}

/// <summary>
/// AES-256-GCM envelope protector using the platform implementation. Failures are explicit;
/// key material is never logged or returned. Key rotation is represented by <c>KeyId</c> on
/// each reference so old content remains decryptable with its original key.
/// </summary>
public sealed class AesGcmEvidenceProtector : IEvidenceProtector
{
    private const byte FormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;
    private readonly string _keyId;

    public AesGcmEvidenceProtector(EvidenceEncryptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.KeyId);

        if (string.IsNullOrWhiteSpace(options.Base64Key))
        {
            throw new InvalidOperationException(
                "Evidence encryption is not configured. Provide a 32-byte key via the secret store.");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(options.Base64Key);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException("Evidence encryption key is not valid base64.", exception);
        }

        if (key.Length != 32)
        {
            throw new InvalidOperationException("Evidence encryption requires a 32-byte AES-256 key.");
        }

        _key = key;
        _keyId = options.KeyId.Trim();
    }

    public EvidenceProtectedContent Protect(ReadOnlySpan<byte> plaintext, string associatedData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(associatedData);

        var nonce = new byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);
        var tag = new byte[TagSize];
        var ciphertext = new byte[plaintext.Length];
        var associated = Encoding.UTF8.GetBytes(associatedData);

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associated);

        var payload = new byte[1 + NonceSize + TagSize + ciphertext.Length];
        payload[0] = FormatVersion;
        nonce.CopyTo(payload.AsSpan(1, NonceSize));
        tag.CopyTo(payload.AsSpan(1 + NonceSize, TagSize));
        ciphertext.CopyTo(payload.AsSpan(1 + NonceSize + TagSize));
        return new EvidenceProtectedContent(payload, _keyId);
    }

    public byte[] Unprotect(
        ReadOnlySpan<byte> ciphertext,
        string keyId,
        string associatedData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associatedData);
        if (!string.Equals(keyId, _keyId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Evidence content was encrypted with key '{keyId}', which is not available.");
        }

        if (ciphertext.Length < 1 + NonceSize + TagSize || ciphertext[0] != FormatVersion)
        {
            throw new InvalidOperationException("Evidence content is not a supported encrypted format.");
        }

        var nonce = ciphertext.Slice(1, NonceSize);
        var tag = ciphertext.Slice(1 + NonceSize, TagSize);
        var body = ciphertext[(1 + NonceSize + TagSize)..];
        var plaintext = new byte[body.Length];
        var associated = Encoding.UTF8.GetBytes(associatedData);

        using var aes = new AesGcm(_key, TagSize);
        try
        {
            aes.Decrypt(nonce, body, tag, plaintext, associated);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidOperationException(
                "Evidence content failed integrity verification.", exception);
        }

        return plaintext;
    }
}