using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Trex.Api.Security;

namespace Trex.Api.Tests;

public sealed class DataProtectionSetupTests : IDisposable
{
    private readonly string _keysDirectory =
        Path.Combine(Path.GetTempPath(), "trex-dp-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Keys_persist_across_a_restart_when_a_directory_is_configured()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionSetup.KeysDirectorySetting] = _keysDirectory
            })
            .Build();

        // First "process": protect a value.
        var first = BuildProvider(configuration);
        var protectedValue = first.CreateProtector("test-purpose").Protect("secret-value");
        Assert.True(
            Directory.Exists(_keysDirectory)
            && Directory.EnumerateFiles(_keysDirectory, "key-*.xml").Any(),
            "The key ring was not written to the configured directory.");

        // Second "process" after a restart: the same key ring must decrypt it.
        var second = BuildProvider(configuration);
        Assert.Equal(
            "secret-value",
            second.CreateProtector("test-purpose").Unprotect(protectedValue));
    }

    [Fact]
    public void No_directory_means_the_key_ring_is_ephemeral()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();

        Assert.True(DataProtectionSetup.IsEphemeral(configuration));

        var configured = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionSetup.KeysDirectorySetting] = _keysDirectory
            })
            .Build();
        Assert.False(DataProtectionSetup.IsEphemeral(configured));
    }

    private static IDataProtectionProvider BuildProvider(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTrexDataProtection(configuration);
        return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
    }

    public void Dispose()
    {
        if (Directory.Exists(_keysDirectory))
        {
            Directory.Delete(_keysDirectory, recursive: true);
        }
    }
}
