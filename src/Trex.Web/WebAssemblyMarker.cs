namespace Trex.Web;

/// <summary>
/// Assembly marker for the Blazor presentation layer. The UI may depend on application
/// contracts and domain types, never on infrastructure implementations.
/// </summary>
public static class WebAssemblyMarker
{
    /// <summary>Keeps application and domain references visible at runtime for architecture checks.</summary>
    public static Type ApplicationMarker => typeof(Application.ApplicationAssemblyMarker);

    /// <summary>Keeps the domain project reference visible at runtime for architecture checks.</summary>
    public static Type DomainMarker => typeof(Domain.DomainAssemblyMarker);
}