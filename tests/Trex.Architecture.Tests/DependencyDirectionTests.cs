using System.Reflection;

using Trex.Agents;
using Trex.Api;
using Trex.Application;
using Trex.Domain;
using Trex.Infrastructure;
using Trex.Sandbox.Runner;
using Trex.Web;

namespace Trex.Architecture.Tests;

/// <summary>
/// Lightweight dependency-direction guard. It fails when a project starts referencing a
/// layer it must not know about, without requiring an external architecture-test package.
/// </summary>
public sealed class DependencyDirectionTests
{
    private static readonly Dictionary<string, string[]> AllowedTrexReferences = new(StringComparer.Ordinal)
    {
        ["Trex.Domain"] = [],
        ["Trex.Application"] = ["Trex.Domain"],
        ["Trex.Infrastructure"] = ["Trex.Application", "Trex.Domain"],
        ["Trex.Api"] = ["Trex.Application", "Trex.Infrastructure", "Trex.Domain"],
        ["Trex.Web"] = ["Trex.Application", "Trex.Domain"],
        ["Trex.Agents"] = ["Trex.Application", "Trex.Domain"],
        ["Trex.Sandbox.Runner"] = ["Trex.Application", "Trex.Domain"]
    };

    private static readonly Assembly[] SolutionAssemblies =
    [
        typeof(DomainAssemblyMarker).Assembly,
        typeof(ApplicationAssemblyMarker).Assembly,
        typeof(InfrastructureAssemblyMarker).Assembly,
        typeof(ApiAssemblyMarker).Assembly,
        typeof(WebAssemblyMarker).Assembly,
        typeof(AgentsAssemblyMarker).Assembly,
        typeof(SandboxRunnerAssemblyMarker).Assembly
    ];

    [Fact]
    public void Projects_reference_only_permitted_trex_assemblies()
    {
        foreach (var assembly in SolutionAssemblies)
        {
            var projectName = assembly.GetName().Name!;
            var actual = assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name ?? string.Empty)
                .Where(name => name.StartsWith("Trex.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .ToArray();

            var expected = AllowedTrexReferences[projectName]
                .Order(StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Microsoft.Extensions.AI")]
    [InlineData("Npgsql")]
    [InlineData("OpenTelemetry")]
    public void Domain_does_not_reference_infrastructure_frameworks(string forbiddenPrefix)
    {
        var references = typeof(DomainAssemblyMarker).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty);

        Assert.DoesNotContain(
            references,
            name => name.StartsWith(forbiddenPrefix, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Npgsql")]
    [InlineData("OpenTelemetry")]
    public void Application_does_not_reference_infrastructure_frameworks(string forbiddenPrefix)
    {
        var references = typeof(ApplicationAssemblyMarker).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty);

        Assert.DoesNotContain(
            references,
            name => name.StartsWith(forbiddenPrefix, StringComparison.Ordinal));
    }
}