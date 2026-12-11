namespace Trex.Agents;

/// <summary>
/// Assembly marker for agent orchestration components. Agent implementations may use
/// application abstractions and domain types, never infrastructure or hosting details.
/// </summary>
public static class AgentsAssemblyMarker
{
    /// <summary>Keeps application and domain references visible at runtime for architecture checks.</summary>
    public static Type ApplicationMarker => typeof(Application.ApplicationAssemblyMarker);

    /// <summary>Keeps the domain project reference visible at runtime for architecture checks.</summary>
    public static Type DomainMarker => typeof(Domain.DomainAssemblyMarker);
}