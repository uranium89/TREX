namespace Trex.Infrastructure;

/// <summary>
/// Assembly marker used by architecture tests. Infrastructure implements application
/// ports using concrete technologies such as PostgreSQL, HTTP, and telemetry exporters.
/// </summary>
public static class InfrastructureAssemblyMarker
{
    /// <summary>Keeps application and domain references visible at runtime for architecture checks.</summary>
    public static Type ApplicationMarker => typeof(Application.ApplicationAssemblyMarker);

    /// <summary>Keeps the domain project reference visible at runtime for architecture checks.</summary>
    public static Type DomainMarker => typeof(Domain.DomainAssemblyMarker);
}