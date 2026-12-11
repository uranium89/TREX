namespace Trex.Sandbox.Runner;

/// <summary>
/// Assembly marker for the sandbox runner host. Execution implementations are added in
/// the sandbox milestone behind the runner abstraction; this baseline only establishes
/// the process boundary and dependency direction.
/// </summary>
public static class SandboxRunnerAssemblyMarker
{
    /// <summary>Keeps application and domain references visible at runtime for architecture checks.</summary>
    public static Type ApplicationMarker => typeof(Application.ApplicationAssemblyMarker);

    /// <summary>Keeps the domain project reference visible at runtime for architecture checks.</summary>
    public static Type DomainMarker => typeof(Domain.DomainAssemblyMarker);
}