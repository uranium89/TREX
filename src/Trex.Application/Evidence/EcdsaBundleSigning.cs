using System.Security.Cryptography;

using Trex.Application.Evidence;

namespace Trex.Application.Evidence;

public sealed record EvidenceSigningOptions
{
    public string KeyId { get; init; } = string.Empty;

    /// <summary>PKCS#8 private key PEM. Supply it through the secret store.</summary>
    public string PrivateKeyPem { get; init; } = string.Empty;
}

/// <summary>
/// ECDSA P-256 (ES256) manifest signer using platform cryptography. Private key material is
/// loaded once and never logged or returned.
/// </summary>
public sealed class EcdsaEvidenceBundleSigner : IEvidenceBundleSigner, IDisposable
{
    private readonly ECDsa _key;

    public EcdsaEvidenceBundleSigner(EvidenceSigningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.KeyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PrivateKeyPem);

        try
        {
            _key = ECDsa.Create();
            _key.ImportFromPem(options.PrivateKeyPem);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidOperationException("Evidence signing key material is invalid.", exception);
        }

        KeyId = options.KeyId.Trim();
    }

    public string KeyId { get; }

    public string Algorithm => "ES256";

    public byte[] Sign(ReadOnlySpan<byte> data) =>
        _key.SignData(data, HashAlgorithmName.SHA256);

    public void Dispose() => _key.Dispose();
}

/// <summary>
/// Verifies ES256 signatures against a configured set of public keys. Keys are identified by
/// id so rotated or historical bundles can be verified with the matching key.
/// </summary>
public sealed class EcdsaEvidenceBundleVerifier : IEvidenceBundleSignatureVerifier, IDisposable
{
    private readonly Dictionary<string, ECDsa> _keys = new(StringComparer.Ordinal);

    public EcdsaEvidenceBundleVerifier(IReadOnlyDictionary<string, string> publicKeysPem)
    {
        ArgumentNullException.ThrowIfNull(publicKeysPem);
        foreach (var (keyId, pem) in publicKeysPem)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
            ArgumentException.ThrowIfNullOrWhiteSpace(pem);
            var key = ECDsa.Create();
            try
            {
                key.ImportFromPem(pem);
            }
            catch (CryptographicException exception)
            {
                key.Dispose();
                throw new InvalidOperationException(
                    $"Evidence verification key '{keyId}' is invalid.", exception);
            }

            _keys[keyId] = key;
        }
    }

    public bool Verify(
        string keyId,
        string algorithm,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> signature)
    {
        if (!string.Equals(algorithm, "ES256", StringComparison.Ordinal)
            || !_keys.TryGetValue(keyId, out var key))
        {
            return false;
        }

        try
        {
            return key.VerifyData(data, signature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        foreach (var key in _keys.Values)
        {
            key.Dispose();
        }
    }
}