using Trex.Application.Sandbox;
using Trex.Infrastructure.Sandbox;

namespace Trex.Infrastructure.Tests.Sandbox;

public sealed class DockerSandboxCommandBuilderTests
{
    private static readonly SandboxImage Image = SandboxImage.Create(
        "busybox",
        "sha256:73aaf090f3d85aa34ee199857f03fa3a95c8ede2ffd4cc2cdb5b94e566b11662");

    private static readonly string[] EchoCommand = ["sh", "-c", "echo ok"];

    private static SandboxSpec Spec() => new(
        "tenant-a",
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Image,
        new Dictionary<string, string> { ["B"] = "2", ["A"] = "1" },
        new SandboxLimits(750, 128L * 1024 * 1024, 64, TimeSpan.FromSeconds(30)),
        4096);

    [Fact]
    public void Image_reference_requires_an_immutable_digest()
    {
        Assert.Throws<ArgumentException>(() => SandboxImage.Parse("busybox:latest"));
        Assert.Throws<ArgumentException>(
            () => SandboxImage.Create("busybox", "sha256:abc"));

        var image = SandboxImage.Parse(
            "busybox@sha256:73aaf090f3d85aa34ee199857f03fa3a95c8ede2ffd4cc2cdb5b94e566b11662");
        Assert.Equal("busybox", image.Repository);
        Assert.StartsWith("sha256:", image.Digest, StringComparison.Ordinal);
    }

    [Fact]
    public void Limits_reject_values_outside_the_hard_bounds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SandboxLimits(10, 128L * 1024 * 1024, 64, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SandboxLimits(500, 1024, 64, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SandboxLimits(500, 128L * 1024 * 1024, 1, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SandboxLimits(500, 128L * 1024 * 1024, 64, TimeSpan.Zero));
    }

    [Fact]
    public void Run_arguments_add_the_host_gateway_only_when_a_proxy_is_injected()
    {
        var proxied = new SandboxSpec(
            "tenant-a",
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Image,
            new Dictionary<string, string>
            {
                ["HTTP_PROXY"] = "http://host.docker.internal:1234",
                ["HTTPS_PROXY"] = "http://host.docker.internal:1234"
            });
        var arguments = DockerSandboxCommandBuilder.BuildRun(
            "trex-run-abc",
            "trex-net-abc",
            proxied,
            new SandboxExecutionRequest(["true"]),
            new DockerSandboxOptions());

        var text = string.Join(' ', arguments);
        Assert.Contains("--add-host host.docker.internal:host-gateway", text, StringComparison.Ordinal);

        var direct = DockerSandboxCommandBuilder.BuildRun(
            "trex-run-abc",
            "trex-net-abc",
            Spec(),
            new SandboxExecutionRequest(["true"]),
            new DockerSandboxOptions());
        Assert.DoesNotContain("--add-host", direct);
    }

    [Fact]
    public void Run_arguments_enforce_least_privilege_and_resource_limits()
    {
        var request = new SandboxExecutionRequest(EchoCommand);

        var arguments = DockerSandboxCommandBuilder.BuildRun(
            "trex-run-abc", "trex-net-abc", Spec(), request, new DockerSandboxOptions());

        var text = string.Join(' ', arguments);
        Assert.Contains("--user 65534:65534", text, StringComparison.Ordinal);
        Assert.Contains("--read-only", text, StringComparison.Ordinal);
        Assert.Contains("--cap-drop ALL", text, StringComparison.Ordinal);
        Assert.Contains("--security-opt no-new-privileges", text, StringComparison.Ordinal);
        Assert.Contains("--pids-limit 64", text, StringComparison.Ordinal);
        Assert.Contains("--memory 134217728", text, StringComparison.Ordinal);
        Assert.Contains("--cpus 0.75", text, StringComparison.Ordinal);
        Assert.Contains("--network trex-net-abc", text, StringComparison.Ordinal);
        Assert.Contains("--log-driver none", text, StringComparison.Ordinal);
        Assert.Contains(
            Image.Reference, arguments, StringComparer.Ordinal);
        Assert.Contains("--tmpfs", text, StringComparison.Ordinal);
        Assert.Contains("noexec", text, StringComparison.Ordinal);
        Assert.Equal(EchoCommand, arguments.Skip(arguments.Count - 3));
    }

    [Fact]
    public void Run_arguments_are_deterministic_and_sorted_by_environment_name()
    {
        var first = DockerSandboxCommandBuilder.BuildRun(
            "trex-run-abc",
            "trex-net-abc",
            Spec(),
            new SandboxExecutionRequest(["true"]),
            new DockerSandboxOptions());
        var second = DockerSandboxCommandBuilder.BuildRun(
            "trex-run-abc",
            "trex-net-abc",
            Spec(),
            new SandboxExecutionRequest(["true"]),
            new DockerSandboxOptions());

        Assert.Equal(first, second);
        var a = first.ToList().IndexOf("A=1");
        var b = first.ToList().IndexOf("B=2");
        Assert.True(a < b);
    }

    [Fact]
    public void Network_creation_is_scoped_by_tenant_and_engagement()
    {
        var arguments = DockerSandboxCommandBuilder.BuildNetworkCreate("trex-net-abc", Spec());
        var text = string.Join(' ', arguments);

        Assert.Contains("--label trex.runner.managed=true", text, StringComparison.Ordinal);
        Assert.Contains(
            "--label trex.runner.engagement_id=11111111-1111-1111-1111-111111111111",
            text,
            StringComparison.Ordinal);
        Assert.Contains("--label trex.runner.tenant=tenant-a", text, StringComparison.Ordinal);
        Assert.Contains("--driver bridge", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsafe_resource_names_are_rejected()
    {
        Assert.Throws<ArgumentException>(
            () => DockerSandboxCommandBuilder.BuildNetworkInspect("bad name"));
        Assert.Throws<ArgumentException>(
            () => DockerSandboxCommandBuilder.BuildRemoveContainer("../../evil"));
    }

    [Fact]
    public void Spec_rejects_unsafe_environment_names()
    {
        Assert.Throws<ArgumentException>(
            () => new SandboxSpec(
                "tenant-a",
                Guid.NewGuid(),
                Image,
                new Dictionary<string, string> { ["BAD NAME"] = "value" }));
    }

    [Fact]
    public void Sandbox_options_reject_unsafe_settings()
    {
        Assert.Throws<InvalidOperationException>(
            () => new DockerSandboxOptions { NonRootUser = "0:0" }.Validate());
        Assert.Throws<InvalidOperationException>(
            () => new DockerSandboxOptions { NonRootUser = "1000:0" }.Validate());
        Assert.Throws<InvalidOperationException>(
            () => new DockerSandboxOptions { NonRootUser = "nobody" }.Validate());
        Assert.Throws<InvalidOperationException>(
            () => new DockerSandboxOptions { UseReadOnlyRootFilesystem = false }.Validate());
        Assert.Throws<InvalidOperationException>(
            () => new DockerSandboxOptions { UseInternalNetwork = false }.Validate());

        Assert.NotNull(new DockerSandboxOptions().Validate());
        Assert.NotNull(new DockerSandboxOptions { NonRootUser = "1000:1000" }.Validate());
    }
}