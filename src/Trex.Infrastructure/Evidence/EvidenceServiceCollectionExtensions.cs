using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Evidence;
using Trex.Application.Sandbox;
using Trex.Application.Tools;

namespace Trex.Infrastructure.Evidence;

public sealed record EvidenceServiceOptions
{
    public EvidenceCaptureOptions Capture { get; init; } = new();

    public EvidenceEncryptionOptions Encryption { get; init; } = new();

    public EvidenceRedactionOptions Redaction { get; init; } = new();

    public EvidenceAccessOptions Access { get; init; } = new();
}

public static class EvidenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the production evidence pipeline. Encryption options are required; a missing
    /// or invalid key fails closed at composition time.
    /// </summary>
    public static IServiceCollection AddTrexEvidence(
        this IServiceCollection services,
        EvidenceServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var encryption = options.Encryption;
        services.AddSingleton<IEvidenceRedactor>(
            new RedactingEvidenceRedactor(options.Redaction));
        services.AddSingleton<IEvidenceProtector>(new AesGcmEvidenceProtector(encryption));
        services.AddSingleton<IEvidenceAccessPolicy>(
            new ConfiguredEvidenceAccessPolicy(options.Access));
        services.AddScoped<IEvidenceRepository, EfEvidenceRepository>();
        services.AddScoped<IEvidenceBlobStore, EfEvidenceBlobStore>();
        services.AddScoped(sp => new EvidenceCaptureService(
            sp.GetRequiredService<IEvidenceRedactor>(),
            sp.GetRequiredService<IEvidenceProtector>(),
            sp.GetRequiredService<IEvidenceBlobStore>(),
            sp.GetRequiredService<IEvidenceRepository>(),
            sp.GetRequiredService<Application.Time.IClock>(),
            options.Capture,
            sp.GetService<Application.Identity.ITenantContext>()));
        services.AddScoped<IEvidenceReader, EvidenceReader>();
        services.AddScoped<EvidenceAccessService>();
        services.AddScoped<IToolEvidenceCapture, PersistentToolEvidenceCapture>();
        return services;
    }

    /// <summary>
    /// Registers signed-bundle export. The signing key is supplied by the secret store; the
    /// verifier CLI can be used independently with a public key and key id.
    /// </summary>
    public static IServiceCollection AddTrexEvidenceBundles(
        this IServiceCollection services,
        EvidenceSigningOptions signing)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(signing);

        services.AddSingleton<IEvidenceBundleSigner>(new EcdsaEvidenceBundleSigner(signing));
        services.AddScoped<EvidenceBundleService>();
        return services;
    }

    public static IServiceCollection AddTrexBrowserCapture(
        this IServiceCollection services,
        BrowserCaptureOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IBrowserCaptureSessionStore, EfBrowserCaptureSessionStore>();
        services.AddScoped(sp => new BrowserCaptureService(
            sp.GetRequiredService<IBrowserCaptureSessionStore>(),
            sp.GetRequiredService<IEgressAuthorizer>(),
            sp.GetRequiredService<EvidenceCaptureService>(),
            sp.GetRequiredService<Application.Audit.AuditService>(),
            sp.GetRequiredService<Application.Time.IClock>(),
            options,
            sp.GetService<Application.Identity.ITenantContext>()));
        return services;
    }
}