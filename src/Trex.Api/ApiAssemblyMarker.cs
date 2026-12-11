namespace Trex.Api;

/// <summary>
/// Assembly marker for the HTTP host. The API may compose application and infrastructure
/// services; it should not contain domain rules.
/// </summary>
public static class ApiAssemblyMarker
{
    /// <summary>Keeps application, infrastructure, and domain references visible to architecture checks.</summary>
    public static Type ApplicationMarker => typeof(Application.ApplicationAssemblyMarker);

    /// <summary>Keeps the infrastructure project reference visible at runtime for architecture checks.</summary>
    public static Type InfrastructureMarker => typeof(Infrastructure.InfrastructureAssemblyMarker);

    /// <summary>Keeps the domain project reference visible at runtime for architecture checks.</summary>
    public static Type DomainMarker => typeof(Domain.DomainAssemblyMarker);
}