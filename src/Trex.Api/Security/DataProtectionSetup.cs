using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace Trex.Api.Security;

/// <summary>
/// Configures ASP.NET Data Protection so protected values (stored LLM API keys,
/// application credentials) stay readable after a restart. Without a durable key
/// repository the default key ring is ephemeral in containers.
/// </summary>
public static partial class DataProtectionSetup
{
    /// <summary>Configuration key holding the directory for the key ring.</summary>
    public const string KeysDirectorySetting = "DataProtection:KeysDirectory";

    /// <summary>Stable application name; changing it discards the existing key ring.</summary>
    public const string ApplicationName = "Trex.Api";

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "{Setting} is not configured: the Data Protection key ring is ephemeral, so stored credentials and LLM API keys become unreadable after a restart.")]
    public static partial void LogEphemeralKeyRing(ILogger logger, string setting);

    public static IServiceCollection AddTrexDataProtection(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var builder = services
            .AddDataProtection()
            .SetApplicationName(ApplicationName);

        var keysDirectory = configuration[KeysDirectorySetting];
        if (!string.IsNullOrWhiteSpace(keysDirectory))
        {
            builder.PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
        }

        return services;
    }

    /// <summary>
    /// True when no durable key directory is configured. The caller decides how loud
    /// to be about it: Development can run with an ephemeral ring, deployments cannot
    /// afford one silently.
    /// </summary>
    public static bool IsEphemeral(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration[KeysDirectorySetting]);
}
