namespace Trex.Infrastructure.Tests.Deployment;

/// <summary>Guards the safe defaults of the first-class Docker Compose deployment.</summary>
public sealed class DockerComposeDeploymentTests
{
    [Fact]
    public void Compose_stack_keeps_database_internal_and_application_ports_on_localhost()
    {
        var compose = Read("compose.yaml");

        Assert.Contains("postgres:17-alpine@sha256:", compose, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1:${TREX_API_PORT:-8080}:8080", compose, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1:${TREX_WEB_PORT:-8081}:8080", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("\"5432:5432\"", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("0.0.0.0:", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_stack_is_hardened_and_persistent()
    {
        var compose = Read("compose.yaml");

        Assert.Contains("no-new-privileges:true", compose, StringComparison.Ordinal);
        Assert.Contains("cap_drop:", compose, StringComparison.Ordinal);
        Assert.Contains("read_only: true", compose, StringComparison.Ordinal);
        Assert.Contains("pids_limit:", compose, StringComparison.Ordinal);
        Assert.Contains("mem_limit:", compose, StringComparison.Ordinal);
        Assert.Contains("healthcheck:", compose, StringComparison.Ordinal);
        Assert.Contains("restart: unless-stopped", compose, StringComparison.Ordinal);
        Assert.Contains("trex-db-data:", compose, StringComparison.Ordinal);
        Assert.Contains("trex-app-data:", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("/var/run/docker.sock", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_keeps_assessment_execution_fail_closed()
    {
        var compose = Read("compose.yaml");

        Assert.Contains(
            "Auth__AllowHeaderFallback: ${TREX_ALLOW_HEADER_FALLBACK:-false}",
            compose,
            StringComparison.Ordinal);
        Assert.Contains("No Docker socket is mounted", compose, StringComparison.Ordinal);
        Assert.Contains("assessment execution is", compose, StringComparison.Ordinal);
        Assert.Contains("fail-closed", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Web_image_pins_base_images_and_runs_non_root()
    {
        var dockerfile = Read("Dockerfile.web");

        Assert.Contains("@sha256:", dockerfile, StringComparison.Ordinal);
        Assert.Contains("USER 65534:65534", dockerfile, StringComparison.Ordinal);
        Assert.Contains("nginxinc/nginx-unprivileged:", dockerfile, StringComparison.Ordinal);
        Assert.Contains("npm run build", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("Trex.Web.dll", dockerfile, StringComparison.Ordinal);
    }

    [Fact]
    public void Example_environment_contains_placeholders_only()
    {
        var example = Read(".env.example");

        Assert.Contains("TREX_DB_PASSWORD=replace-with-a-long-random-password", example, StringComparison.Ordinal);
        Assert.Contains("TREX_ALLOW_HEADER_FALLBACK=false", example, StringComparison.Ordinal);
        Assert.DoesNotContain("ci-only", example, StringComparison.Ordinal);
        Assert.DoesNotContain("compose-smoke", example, StringComparison.Ordinal);
    }

    [Fact]
    public void Pi_bridge_profile_is_opt_in_hardened_and_has_no_host_port()
    {
        var compose = Read("compose.yaml");
        var start = compose.IndexOf("  pi-bridge:", StringComparison.Ordinal);
        Assert.True(start >= 0, "compose.yaml must define the pi-bridge service.");
        var end = compose.IndexOf("\nnetworks:", start, StringComparison.Ordinal);
        var block = compose[start..end];

        Assert.Contains("profiles:", block, StringComparison.Ordinal);
        Assert.Contains("- pi", block, StringComparison.Ordinal);
        Assert.Contains("no-new-privileges:true", block, StringComparison.Ordinal);
        Assert.Contains("cap_drop:", block, StringComparison.Ordinal);
        Assert.Contains("mem_limit:", block, StringComparison.Ordinal);
        Assert.Contains("cpus:", block, StringComparison.Ordinal);
        Assert.Contains("pids_limit:", block, StringComparison.Ordinal);
        Assert.Contains("healthcheck:", block, StringComparison.Ordinal);
        Assert.DoesNotContain("ports:", block, StringComparison.Ordinal);
        Assert.Contains("PI_AGENT_DIR:-~/.pi/agent", block, StringComparison.Ordinal);
        Assert.Contains("TREX_MCP_API_KEY: ${TREX_MCP_API_KEY:-}", block, StringComparison.Ordinal);

        Assert.Contains(
            "PiBridge__Enabled: ${TREX_PI_BRIDGE_ENABLED:-false}",
            compose,
            StringComparison.Ordinal);
        Assert.Contains(
            "PiBridge__BaseUrl: ${TREX_PI_BRIDGE_BASE_URL:-http://pi-bridge:8090}",
            compose,
            StringComparison.Ordinal);
        Assert.Contains(
            "PiBridge__AuthToken: ${PI_BRIDGE_AUTH_TOKEN:-}",
            compose,
            StringComparison.Ordinal);

        var example = Read(".env.example");
        Assert.Contains("TREX_PI_BRIDGE_ENABLED=false", example, StringComparison.Ordinal);
        Assert.Contains("PI_BRIDGE_AUTH_TOKEN=", example, StringComparison.Ordinal);
        Assert.Contains("TREX_MCP_API_KEY=", example, StringComparison.Ordinal);
        Assert.Contains("PI_AGENT_DIR=", example, StringComparison.Ordinal);
    }

    private static string Read(string relativePath)
    {
        var root = FindRepositoryRoot();
        return File.ReadAllText(Path.Combine(root, relativePath));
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