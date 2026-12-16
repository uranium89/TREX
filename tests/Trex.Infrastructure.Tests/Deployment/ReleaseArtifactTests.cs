namespace Trex.Infrastructure.Tests.Deployment;

/// <summary>Guards the release supply-chain invariants in repository configuration.</summary>
public sealed class ReleaseArtifactTests
{
    [Fact]
    public void Dockerfile_pins_every_base_image_by_digest()
    {
        var dockerfile = File.ReadAllLines(Path.Combine(FindRepositoryRoot(), "Dockerfile"));
        var fromLines = dockerfile
            .Where(line => line.TrimStart().StartsWith("FROM ", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(fromLines);
        Assert.All(fromLines, line =>
            Assert.Contains("@sha256:", line, StringComparison.Ordinal));
    }

    [Fact]
    public void Release_workflow_scans_signs_and_publishes_provenance()
    {
        var workflow = File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), ".github", "workflows", "release.yml"));

        Assert.Contains("severity: CRITICAL,HIGH", workflow, StringComparison.Ordinal);
        Assert.Contains("trivyignores: .trivyignore.yaml", workflow, StringComparison.Ordinal);
        // The release pushes the exact candidate that was scanned instead of rebuilding it,
        // and attests the SBOMs it signs.
        Assert.Contains("docker push", workflow, StringComparison.Ordinal);
        Assert.Contains("release-candidate", workflow, StringComparison.Ordinal);
        Assert.Contains("cosign attest --yes", workflow, StringComparison.Ordinal);
        Assert.Contains("cosign sign --yes", workflow, StringComparison.Ordinal);
        Assert.Contains("cosign sign-blob --yes", workflow, StringComparison.Ordinal);
        Assert.Contains("id-token: write", workflow, StringComparison.Ordinal);
        Assert.Contains("deploy/docker/smoke.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("Require the tag to point at a commit on main", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("uses: actions/checkout@v", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void Release_workflow_builds_scans_and_signs_api_and_web_images()
    {
        var workflow = File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), ".github", "workflows", "release.yml"));

        Assert.Contains("Dockerfile.web", workflow, StringComparison.Ordinal);
        Assert.Contains("web_image", workflow, StringComparison.Ordinal);
        Assert.Contains("web-digest", workflow, StringComparison.Ordinal);
        Assert.Contains("trex-web.spdx.json", workflow, StringComparison.Ordinal);
        Assert.Contains("cosign sign --yes \"${WEB_IMAGE}@${WEB_DIGEST}\"", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void Release_verification_stack_pins_database_and_disables_privileges()
    {
        var compose = File.ReadAllText(
            Path.Combine(
                FindRepositoryRoot(), "deploy", "release-verify", "compose.yaml"));

        Assert.Contains("postgres:17-alpine@sha256:", compose, StringComparison.Ordinal);
        Assert.Contains("no-new-privileges:true", compose, StringComparison.Ordinal);
        Assert.Contains("cap_drop:", compose, StringComparison.Ordinal);
        Assert.Contains("read_only: true", compose, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Trex.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Repository root was not found.");
    }
}