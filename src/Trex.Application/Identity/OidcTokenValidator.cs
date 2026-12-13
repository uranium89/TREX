using System.Security.Claims;
using System.Text.Json;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Trex.Domain.Identity;
namespace Trex.Application.Identity;

public sealed record OidcOptions
{
    public string Authority { get; init; } = string.Empty;

    public string Audience { get; init; } = string.Empty;

    public string? Issuer { get; init; }

    public bool RequireHttpsMetadata { get; init; } = true;

    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromMinutes(1);

    public string TenantClaim { get; init; } = "trex_tenant";

    public string RolesClaim { get; init; } = "roles";

    public IReadOnlyList<string> AllowedAlgorithms { get; init; } = ["RS256", "ES256"];
}

public sealed class OidcValidationException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface IOidcTokenValidator
{
    Task<AuthenticatedUser> ValidateAsync(
        string idToken,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Validates OIDC ID tokens with platform JWT libraries. Production uses authority discovery
/// and JWKS; tests can supply explicit validation parameters. Tenant and roles are read only
/// from validated claims; unknown roles are ignored.
/// </summary>
public sealed class OidcTokenValidator : IOidcTokenValidator
{
    private readonly JsonWebTokenHandler _handler = new();
    private readonly ConfigurationManager<OpenIdConnectConfiguration>? _configuration;
    private readonly TokenValidationParameters _parameters;
    private readonly OidcOptions? _options;

    public OidcTokenValidator(OidcOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Authority);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Audience);
        if (options.RequireHttpsMetadata
            && !options.Authority.StartsWith("https://", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("OIDC authority must use HTTPS.");
        }

        _options = options;
        var metadataAddress = $"{options.Authority.TrimEnd('/')}/.well-known/openid-configuration";
        _configuration = new ConfigurationManager<OpenIdConnectConfiguration>(
            metadataAddress,
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever { RequireHttps = options.RequireHttpsMetadata });
        _parameters = BuildParameters(options, signingKeys: null);
    }

    /// <summary>Test/explicit-key constructor; no network discovery is performed.</summary>
    public OidcTokenValidator(TokenValidationParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        _parameters = parameters.Clone();
    }

    public async Task<AuthenticatedUser> ValidateAsync(
        string idToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idToken, nameof(idToken));

        var parameters = _parameters.Clone();
        if (_configuration is not null)
        {
            var configuration = await _configuration
                .GetConfigurationAsync(cancellationToken)
                .ConfigureAwait(false);
            parameters.IssuerSigningKeys = configuration.SigningKeys;
            parameters.ValidIssuer ??= configuration.Issuer;
        }

        var result = await _handler
            .ValidateTokenAsync(idToken, parameters)
            .ConfigureAwait(false);
        if (!result.IsValid || result.ClaimsIdentity is null)
        {
            throw new OidcValidationException("The OIDC token is not valid.", result.Exception);
        }

        var subject = FindFirst(result.ClaimsIdentity, JwtRegisteredClaimNames.Sub)
            ?? FindFirst(result.ClaimsIdentity, ClaimTypes.NameIdentifier)
            ?? throw new OidcValidationException("The OIDC token has no subject.");
        var tenant = FindFirst(result.ClaimsIdentity, _options?.TenantClaim ?? "trex_tenant")
            ?? FindFirst(result.ClaimsIdentity, "tenant_id")
            ?? FindFirst(result.ClaimsIdentity, "tid")
            ?? throw new OidcValidationException("The OIDC token has no tenant claim.");
        var roleValues = FindAll(result.ClaimsIdentity, _options?.RolesClaim ?? "roles")
            .Concat(FindAll(result.ClaimsIdentity, "role"))
            .Concat(FindAll(result.ClaimsIdentity, ClaimTypes.Role))
            .SelectMany(SplitValues)
            .ToArray();
        var roles = roleValues
            .Select(value => Enum.TryParse<TrexRole>(value, ignoreCase: true, out var role) ? role : (TrexRole?)null)
            .Where(role => role is not null)
            .Select(role => role!.Value)
            .ToArray();
        if (roles.Length == 0)
        {
            throw new OidcValidationException("The OIDC token carries no recognized TREX role.");
        }

        var displayName = FindFirst(result.ClaimsIdentity, "name");
        return AuthenticatedUser.Create(subject, tenant, roles, displayName);
    }

    private static TokenValidationParameters BuildParameters(
        OidcOptions options,
        IEnumerable<SecurityKey>? signingKeys) => new()
        {
            ValidateIssuer = true,
            ValidIssuer = options.Issuer,
            ValidateAudience = true,
            ValidAudience = options.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ClockSkew = options.ClockSkew,
            ValidAlgorithms = options.AllowedAlgorithms
        };

    private static string? FindFirst(ClaimsIdentity identity, string claimType) =>
        identity.FindFirst(claim => string.Equals(claim.Type, claimType, StringComparison.Ordinal))?.Value;

    private static IEnumerable<string> FindAll(ClaimsIdentity identity, string claimType) =>
        identity.FindAll(claim => string.Equals(claim.Type, claimType, StringComparison.Ordinal))
            .Select(claim => claim.Value);

    private static IEnumerable<string> SplitValues(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith('['))
        {
            string[]? parsed = null;
            try
            {
                parsed = JsonSerializer.Deserialize<string[]>(trimmed);
            }
            catch (JsonException)
            {
                // Fall through to delimiter splitting.
            }

            if (parsed is not null)
            {
                return parsed;
            }
        }

        return trimmed.Split(
            [',', ' ', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}