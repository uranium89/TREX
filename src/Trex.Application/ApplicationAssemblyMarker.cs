namespace Trex.Application;

/// <summary>
/// Assembly marker used by architecture tests. Application orchestration may depend on
/// the domain, but not on infrastructure, hosting, or provider SDKs.
/// </summary>
public static class ApplicationAssemblyMarker
{
    /// <summary>Keeps the domain project reference visible at runtime for architecture checks.</summary>
    public static Type DomainMarker => typeof(Domain.DomainAssemblyMarker);
}