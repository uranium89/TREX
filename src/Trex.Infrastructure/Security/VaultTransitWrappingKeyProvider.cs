using System.Net.Http.Json;
using System.Text.Json;

using Trex.Application.Security;

namespace Trex.Infrastructure.Security;

public sealed record VaultTransitOptions
{
    public string BaseAddress { get; init; } = string.Empty;

    /// <summary>Vault token. Supply it through the secret store; never commit it.</summary>
    public string Token { get; init; } = string.Empty;

    public string MountPath { get; init; } = "transit";

    public string KeyName { get; init; } = "trex-envelope";

    /// <summary>Logical key id recorded in envelopes (Vault key version/name).</summary>
    public string KeyId { get; init; } = "vault-transit-v1";
}

/// <summary>
/// HashiCorp Vault Transit adapter. The token is sent only as a request header and is never
/// included in errors or logs. Vault performs the key wrapping; TREX never receives the KEK.
/// </summary>
public sealed class VaultTransitWrappingKeyProvider : IKeyWrappingProvider
{
    private readonly HttpClient _client;
    private readonly VaultTransitOptions _options;

    public VaultTransitWrappingKeyProvider(HttpClient client, VaultTransitOptions options)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentException.ThrowIfNullOrWhiteSpace(options.BaseAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Token);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.MountPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.KeyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.KeyId);
    }

    public string ActiveKeyId => _options.KeyId;

    public async Task<WrappedKey> WrapAsync(
        ReadOnlyMemory<byte> dataKey,
        string associatedData,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(associatedData);
        var payload = new
        {
            plaintext = Convert.ToBase64String(dataKey.Span),
            context = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(associatedData))
        };
        using var request = Request(HttpMethod.Post, $"encrypt/{_options.KeyName}", payload);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var ciphertext = document.RootElement
            .GetProperty("data")
            .GetProperty("ciphertext")
            .GetString();
        if (string.IsNullOrWhiteSpace(ciphertext))
        {
            throw new EnvelopeEncryptionException("The KMS returned an empty wrapped key.");
        }

        return new WrappedKey(
            _options.KeyId,
            "vault-transit",
            System.Text.Encoding.UTF8.GetBytes(ciphertext));
    }

    public async Task<byte[]> UnwrapAsync(
        WrappedKey wrappedKey,
        string associatedData,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wrappedKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(associatedData);
        var payload = new
        {
            ciphertext = System.Text.Encoding.UTF8.GetString(wrappedKey.Ciphertext),
            context = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(associatedData))
        };
        using var request = Request(HttpMethod.Post, $"decrypt/{_options.KeyName}", payload);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var plaintext = document.RootElement
            .GetProperty("data")
            .GetProperty("plaintext")
            .GetString();
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            throw new EnvelopeEncryptionException("The KMS returned an empty data key.");
        }

        try
        {
            return Convert.FromBase64String(plaintext);
        }
        catch (FormatException exception)
        {
            throw new EnvelopeEncryptionException("The KMS returned an invalid data key.", exception);
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object payload)
    {
        var request = new HttpRequestMessage(
            method,
            $"{_options.BaseAddress.TrimEnd('/')}/v1/{_options.MountPath}/{path}")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.TryAddWithoutValidation("X-Vault-Token", _options.Token);
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            throw new EnvelopeEncryptionException("The KMS is unavailable.", exception);
        }

        if (!response.IsSuccessStatusCode)
        {
            response.Dispose();
            throw new EnvelopeEncryptionException(
                $"The KMS rejected the request with status {(int)response.StatusCode}.");
        }

        return response;
    }
}