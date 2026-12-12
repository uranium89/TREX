using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Trex.Application.Identity;

namespace Trex.Web.Services;

public sealed class IdentityApiException(HttpStatusCode statusCode, string message)
    : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

/// <summary>Server-side client for the API identity endpoints.</summary>
public sealed class IdentityApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<CurrentSessionView?> GetMeAsync(CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync("/auth/me", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }

        return await ReadAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CurrentSessionView> ExchangeOidcTokenAsync(
        string idToken,
        CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync(
            "/auth/oidc/exchange",
            new { idToken },
            JsonOptions,
            cancellationToken).ConfigureAwait(false);
        return await ReadAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsync("/auth/logout", null, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new IdentityApiException(
                response.StatusCode, "The session could not be revoked.");
        }
    }

    private static async Task<CurrentSessionView> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new IdentityApiException(response.StatusCode, detail);
        }

        return await response.Content
            .ReadFromJsonAsync<CurrentSessionView>(JsonOptions, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new IdentityApiException(response.StatusCode, "The identity response was empty.");
    }

    private static async Task<string> ReadProblemDetailAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (document.RootElement.TryGetProperty("detail", out var detail)
                && detail.ValueKind == JsonValueKind.String)
            {
                return detail.GetString() ?? response.ReasonPhrase ?? "Identity request failed.";
            }

            if (document.RootElement.TryGetProperty("title", out var title)
                && title.ValueKind == JsonValueKind.String)
            {
                return title.GetString() ?? response.ReasonPhrase ?? "Identity request failed.";
            }
        }
        catch (JsonException)
        {
            // Fall through to the status text.
        }

        return response.ReasonPhrase ?? "Identity request failed.";
    }
}
