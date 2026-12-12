namespace Trex.Infrastructure.Tests.Deployment;

public sealed class HelmChartTests
{
    [Fact]
    public void Chart_defines_replicas_probes_resources_pdb_and_network_policy()
    {
        var root = FindChartRoot();
        var values = File.ReadAllText(Path.Combine(root, "values.yaml"));
        var deployment = File.ReadAllText(Path.Combine(root, "templates", "api-deployment.yaml"));
        var hpa = File.ReadAllText(Path.Combine(root, "templates", "hpa.yaml"));
        var pdb = File.ReadAllText(Path.Combine(root, "templates", "pdb.yaml"));
        var networkPolicy = File.ReadAllText(
            Path.Combine(root, "templates", "networkpolicy.yaml"));

        Assert.Contains("replicas: 2", values, StringComparison.Ordinal);
        Assert.Contains("readinessProbe", deployment, StringComparison.Ordinal);
        Assert.Contains("livenessProbe", deployment, StringComparison.Ordinal);
        Assert.Contains("resources:", deployment, StringComparison.Ordinal);
        Assert.Contains("runAsNonRoot: true", values, StringComparison.Ordinal);
        Assert.Contains("readOnlyRootFilesystem: true", values, StringComparison.Ordinal);
        Assert.Contains("digest: \"\"", values, StringComparison.Ordinal);
        Assert.Contains(".Values.image.digest", deployment, StringComparison.Ordinal);
        Assert.Contains("HorizontalPodAutoscaler", hpa, StringComparison.Ordinal);
        Assert.Contains("PodDisruptionBudget", pdb, StringComparison.Ordinal);
        Assert.Contains("NetworkPolicy", networkPolicy, StringComparison.Ordinal);
        Assert.Contains("trex.selectorLabels", networkPolicy, StringComparison.Ordinal);
        Assert.Contains("kube-system", values, StringComparison.Ordinal);
        Assert.Contains("port: 53", values, StringComparison.Ordinal);
        Assert.Contains("trex.selectorLabels", deployment, StringComparison.Ordinal);
        Assert.Contains("trex.selectorLabels", pdb, StringComparison.Ordinal);
    }

    [Fact]
    public void Chart_does_not_contain_literal_secret_values()
    {
        var root = FindChartRoot();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith("verify.sh", StringComparison.Ordinal))
            {
                continue;
            }

            var content = File.ReadAllText(file);
            Assert.DoesNotContain("ConnectionStrings__Trex=Host=", content, StringComparison.Ordinal);
            Assert.DoesNotContain("ClientSecret:", content, StringComparison.Ordinal);
            Assert.DoesNotContain("apiKey:", content, StringComparison.Ordinal);
        }
    }

    private static string FindChartRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "deploy", "helm", "trex");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Helm chart directory was not found.");
    }
}