using Trex.Application.Sandbox;

if (args.Length >= 1 && string.Equals(args[0], "tools", StringComparison.Ordinal))
{
    return RunTools(args);
}

if (args.Length >= 1 && string.Equals(args[0], "bundles", StringComparison.Ordinal))
{
    return await RunBundlesAsync(args);
}

Console.WriteLine("TREX sandbox runner baseline. No assessment behavior is implemented.");
return 0;

static int RunTools(string[] arguments)
{
    if (arguments.Length >= 2
        && string.Equals(arguments[1], "validate", StringComparison.Ordinal))
    {
        string? catalog = null;
        for (var index = 2; index < arguments.Length; index++)
        {
            if (string.Equals(arguments[index], "--catalog", StringComparison.Ordinal)
                && index + 1 < arguments.Length)
            {
                catalog = arguments[index + 1];
                index++;
            }
            else if (catalog is null && !arguments[index].StartsWith("--", StringComparison.Ordinal))
            {
                catalog = arguments[index];
            }
        }

        if (string.IsNullOrWhiteSpace(catalog))
        {
            Console.Error.WriteLine("Usage: tools validate --catalog <path>");
            return 2;
        }

        var result = ToolCatalogValidator.Validate(catalog);
        if (result.IsValid)
        {
            Console.WriteLine($"Tool catalog '{catalog}' is valid.");
            return 0;
        }

        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine(error);
        }

        return 1;
    }

    Console.Error.WriteLine("Usage: tools validate --catalog <path>");
    return 2;
}

static async Task<int> RunBundlesAsync(string[] arguments)
{
    if (arguments.Length < 2
        || !string.Equals(arguments[1], "verify", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Usage: bundles verify --bundle <path> --key-id <id> --public-key <pem>");
        return 2;
    }

    string? bundle = null;
    string? keyId = null;
    string? publicKey = null;
    for (var index = 2; index < arguments.Length; index++)
    {
        switch (arguments[index])
        {
            case "--bundle" when index + 1 < arguments.Length:
                bundle = arguments[++index];
                break;
            case "--key-id" when index + 1 < arguments.Length:
                keyId = arguments[++index];
                break;
            case "--public-key" when index + 1 < arguments.Length:
                publicKey = arguments[++index];
                break;
        }
    }

    if (string.IsNullOrWhiteSpace(bundle)
        || string.IsNullOrWhiteSpace(keyId)
        || string.IsNullOrWhiteSpace(publicKey))
    {
        Console.Error.WriteLine("Usage: bundles verify --bundle <path> --key-id <id> --public-key <pem>");
        return 2;
    }

    if (!File.Exists(bundle))
    {
        Console.Error.WriteLine($"Bundle '{bundle}' does not exist.");
        return 1;
    }

    using var verifier = new global::Trex.Application.Evidence.EcdsaEvidenceBundleVerifier(
        new Dictionary<string, string> { [keyId] = publicKey });
    var result = new global::Trex.Application.Evidence.EvidenceBundleVerifier(verifier)
        .Verify(await File.ReadAllBytesAsync(bundle));
    foreach (var warning in result.Warnings)
    {
        Console.WriteLine($"warning: {warning}");
    }

    foreach (var error in result.Errors)
    {
        Console.Error.WriteLine($"error: {error}");
    }

    Console.WriteLine(result.IsValid ? "Bundle is valid." : "Bundle verification failed.");
    return result.IsValid ? 0 : 1;
}