using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Domain.Identity;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Identity;
using Trex.Infrastructure.Persistence;

namespace Trex.Admin;

internal static class AdminProgram
{
    private static readonly ActorContext CliActor =
        new("trex-admin-cli", Trex.Domain.Audit.AuditActorCategory.Human);

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintHelp();
            return args.Length == 0 ? 1 : 0;
        }

        if (args[0] == "agent-key")
        {
            return await RunAgentKeyAsync(args.Skip(1).ToArray());
        }

        var parsed = Parse(args.Skip(1).ToArray());
        if (parsed is null)
        {
            PrintHelp();
            return 1;
        }

        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Trex");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine("ConnectionStrings__Trex is required.");
            return 1;
        }

        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning));
        services.AddTrexPersistence(configuration);
        services.AddTrexAudit();
        services.AddTrexIdentity();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        if (parsed.ContainsKey("migrate"))
        {
            await db.Database.MigrateAsync();
            Console.WriteLine("Migrations applied.");
        }

        var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
        var repository = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var tenant = Required(parsed, "tenant");
        var email = Required(parsed, "email");
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);

        switch (args[0])
        {
            case "create-admin":
                return await CreateAdminAsync(accounts, repository, parsed, tenant, email);
            case "unlock":
                return await UnlockAsync(accounts, repository, tenant, email);
            case "issue-reset":
                return await IssueResetAsync(accounts, repository, tenant, email);
            case "disable":
                return await SetEnabledAsync(accounts, repository, tenant, email, false);
            case "enable":
                return await SetEnabledAsync(accounts, repository, tenant, email, true);
            default:
                PrintHelp();
                return 1;
        }
    }

    private static async Task<int> CreateAdminAsync(
        AccountService accounts,
        IAccountRepository repository,
        Dictionary<string, string?> parsed,
        string tenant,
        string email)
    {
        if (await repository.FindByEmailAsync(Account.NormalizeEmail(email)) is not null)
        {
            Console.Error.WriteLine("An account with that email already exists.");
            return 2;
        }

        var displayName = parsed.GetValueOrDefault("display-name") ?? "Administrator";
        var password = ReadPassword();
        if (string.IsNullOrEmpty(password))
        {
            Console.Error.WriteLine("Password was not provided on stdin.");
            return 1;
        }

        try
        {
            var account = await accounts.CreateAsync(
                tenant,
                email,
                displayName,
                password,
                [TrexRole.Admin],
                CliActor,
                Guid.NewGuid().ToString("N"));
            Console.WriteLine($"Created admin {account.Email} in tenant {account.TenantId}.");
            return 0;
        }
        catch (PasswordPolicyException exception)
        {
            Console.Error.WriteLine(string.Join(' ', exception.Errors));
            return 1;
        }
        catch (AccountAlreadyExistsException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static async Task<int> UnlockAsync(
        AccountService accounts,
        IAccountRepository repository,
        string tenant,
        string email)
    {
        var account = await repository.FindByEmailAsync(Account.NormalizeEmail(email));
        if (account is null || account.TenantId != tenant)
        {
            Console.Error.WriteLine("Account not found in that tenant.");
            return 2;
        }

        await accounts.UnlockAsync(tenant, account.Id, CliActor, Guid.NewGuid().ToString("N"));
        Console.WriteLine($"Unlocked {account.Email}.");
        return 0;
    }

    private static async Task<int> IssueResetAsync(
        AccountService accounts,
        IAccountRepository repository,
        string tenant,
        string email)
    {
        var account = await repository.FindByEmailAsync(Account.NormalizeEmail(email));
        if (account is null || account.TenantId != tenant)
        {
            Console.Error.WriteLine("Account not found in that tenant.");
            return 2;
        }

        var (token, expires) = await accounts.IssuePasswordResetAsync(
            tenant, account.Id, CliActor, Guid.NewGuid().ToString("N"));
        Console.WriteLine($"Reset token (shown once, expires {expires:O}): {token}");
        return 0;
    }

    private static async Task<int> SetEnabledAsync(
        AccountService accounts,
        IAccountRepository repository,
        string tenant,
        string email,
        bool enabled)
    {
        var account = await repository.FindByEmailAsync(Account.NormalizeEmail(email));
        if (account is null || account.TenantId != tenant)
        {
            Console.Error.WriteLine("Account not found in that tenant.");
            return 2;
        }

        try
        {
            if (enabled)
            {
                await accounts.EnableAsync(tenant, account.Id, CliActor, Guid.NewGuid().ToString("N"));
            }
            else
            {
                await accounts.DisableAsync(tenant, account.Id, CliActor, Guid.NewGuid().ToString("N"));
            }

            Console.WriteLine($"{(enabled ? "Enabled" : "Disabled")} {account.Email}.");
            return 0;
        }
        catch (LastAdminException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine() ?? string.Empty;
        }

        Console.Error.Write("Password (stdin): ");
        return Console.In.ReadLine() ?? string.Empty;
    }

    private static async Task<int> RunAgentKeyAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintAgentKeyHelp();
            return args.Length == 0 ? 1 : 0;
        }

        var subcommand = args[0];
        var parsed = ParseKeyValue(args.Skip(1).ToArray());
        if (parsed is null)
        {
            PrintAgentKeyHelp();
            return 1;
        }

        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Trex");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine("ConnectionStrings__Trex is required.");
            return 1;
        }

        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning));
        services.AddTrexPersistence(configuration);
        services.AddTrexAudit();
        services.AddTrexIdentity();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var tenant = Required(parsed, "tenant");
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        var keys = scope.ServiceProvider.GetRequiredService<ApiKeyService>();

        switch (subcommand)
        {
            case "create":
                return await CreateKeyAsync(keys, tenant, parsed);
            case "list":
                return await ListKeysAsync(keys, tenant);
            case "rotate":
                return await RotateKeyAsync(keys, tenant, parsed);
            case "revoke":
                return await RevokeKeyAsync(keys, tenant, parsed);
            default:
                PrintAgentKeyHelp();
                return 1;
        }
    }

    private static async Task<int> CreateKeyAsync(
        ApiKeyService keys,
        string tenant,
        Dictionary<string, string?> parsed)
    {
        var name = Required(parsed, "name");
        var capabilities = ParseCapabilities(parsed.GetValueOrDefault("capability"));
        if (capabilities is null)
        {
            Console.Error.WriteLine("Provide at least one --capability <name> (repeatable).");
            return 1;
        }

        var expires = parsed.TryGetValue("expires-days", out var daysValue)
            && int.TryParse(daysValue, out var days)
            && days > 0
                ? DateTimeOffset.UtcNow.AddDays(days)
                : (DateTimeOffset?)null;

        try
        {
            var created = await keys.CreateAsync(
                tenant, name, capabilities, expires, CliActor, Guid.NewGuid().ToString("N"));
            Console.WriteLine($"Created agent key '{created.Name}' ({created.Id:D}).");
            Console.WriteLine($"Key (shown once): {created.PlaintextKey}");
            return 0;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static async Task<int> ListKeysAsync(ApiKeyService keys, string tenant)
    {
        var items = await keys.ListAsync(tenant);
        foreach (var item in items)
        {
            var status = item.RevokedAtUtc is null ? "active" : "revoked";
            Console.WriteLine(
                $"{item.Id:D}  {item.Name}  "
                + $"[{string.Join(',', item.Capabilities.Select(capability => capability.ToString()))}]  {status}");
        }

        return 0;
    }

    private static async Task<int> RotateKeyAsync(
        ApiKeyService keys,
        string tenant,
        Dictionary<string, string?> parsed)
    {
        try
        {
            var rotated = await keys.RotateAsync(
                tenant, RequiredGuid(parsed, "id"), CliActor, Guid.NewGuid().ToString("N"));
            Console.WriteLine($"Rotated agent key '{rotated.Name}' ({rotated.Id:D}).");
            Console.WriteLine($"New key (shown once): {rotated.PlaintextKey}");
            return 0;
        }
        catch (AgentKeyNotFoundException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static async Task<int> RevokeKeyAsync(
        ApiKeyService keys,
        string tenant,
        Dictionary<string, string?> parsed)
    {
        try
        {
            await keys.RevokeAsync(
                tenant, RequiredGuid(parsed, "id"), CliActor, Guid.NewGuid().ToString("N"));
            Console.WriteLine("Agent key revoked.");
            return 0;
        }
        catch (AgentKeyNotFoundException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static HashSet<Capability>? ParseCapabilities(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var result = new HashSet<Capability>();
        foreach (var token in raw.Split(
            ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<Capability>(token, ignoreCase: true, out var capability))
            {
                return null;
            }

            result.Add(capability);
        }

        return result;
    }

    private static Guid RequiredGuid(Dictionary<string, string?> parsed, string key) =>
        parsed.TryGetValue(key, out var value) && Guid.TryParse(value, out var id)
            ? id
            : throw new ArgumentException($"--{key} must be a GUID.");

    private static Dictionary<string, string?>? ParseKeyValue(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var capabilities = new List<string>();
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            var key = arg[2..];
            if (key is "migrate")
            {
                result[key] = "true";
                continue;
            }

            if (index + 1 >= args.Length)
            {
                return null;
            }

            if (key == "capability")
            {
                capabilities.Add(args[++index]);
                continue;
            }

            result[key] = args[++index];
        }

        if (capabilities.Count > 0)
        {
            result["capability"] = string.Join(',', capabilities);
        }

        return result;
    }

    private static void PrintAgentKeyHelp()
    {
        Console.WriteLine("""
            TREX agent key administration.

            Usage:
              Trex.Admin agent-key create --tenant <id> --name <n> [--capability <c>]... [--expires-days <n>]
              Trex.Admin agent-key list --tenant <id>
              Trex.Admin agent-key rotate --tenant <id> --id <guid>
              Trex.Admin agent-key revoke --tenant <id> --id <guid>

            The key is printed once at create/rotate and is stored only as a hash.
            """);
    }

    private static Dictionary<string, string?>? Parse(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            var key = arg[2..];
            if (key is "migrate")
            {
                result[key] = "true";
                continue;
            }

            if (index + 1 >= args.Length)
            {
                return null;
            }

            result[key] = args[++index];
        }

        return result;
    }

    private static string Required(Dictionary<string, string?> parsed, string key) =>
        parsed.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"--{key} is required.");

    private static void PrintHelp()
    {
        Console.WriteLine("""
            TREX account administration.

            Usage:
              Trex.Admin create-admin --tenant <id> --email <email> [--display-name <name>] [--migrate]
              Trex.Admin unlock --tenant <id> --email <email>
              Trex.Admin issue-reset --tenant <id> --email <email>
              Trex.Admin disable --tenant <id> --email <email>
              Trex.Admin enable --tenant <id> --email <email>
              Trex.Admin agent-key create --tenant <id> --name <n> [--capability <c>]... [--expires-days <n>]
              Trex.Admin agent-key list --tenant <id>
              Trex.Admin agent-key rotate --tenant <id> --id <guid>
              Trex.Admin agent-key revoke --tenant <id> --id <guid>

            The initial password is read from stdin, never argv:
              printf '%s\n' "$TREX_ADMIN_PASSWORD" | dotnet run --project tools/Trex.Admin -- \
                create-admin --tenant default --email admin@example.com
            """);
    }
}