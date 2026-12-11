using System.Net;

namespace Trex.Application.Scope;

/// <summary>
/// Resolves a concrete host to the address set used for a scope decision. Implementations
/// must resolve at decision time; a cached address set would weaken DNS-rebinding defense.
/// </summary>
public interface IScopeResolver
{
    Task<IReadOnlyList<IPAddress>> ResolveAsync(
        string host,
        CancellationToken cancellationToken = default);
}